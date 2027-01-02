using System.Globalization;
using Microsoft.AspNetCore.Diagnostics;

namespace ScheduleService.Api;

/// <summary>Turns a <see cref="RequestException"/> into the answer that it stands for.</summary>
internal sealed class RequestExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    private const int RetryAfterSeconds = 60;

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not RequestException requestException)
        {
            return false;
        }

        var response = httpContext.Response;
        response.StatusCode = requestException.StatusCode;
        if (requestException.StatusCode == StatusCodes.Status503ServiceUnavailable)
        {
            response.Headers.RetryAfter = RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        }
        if (requestException.StatusCode == StatusCodes.Status401Unauthorized)
        {
            response.Headers.WWWAuthenticate = "Bearer";
        }
        var problem = new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails =
            {
                Status = requestException.StatusCode,
                Detail = requestException.Message,
            },
        };
        var isWritten = await problems.TryWriteAsync(problem);
        return isWritten;
    }
}
