using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace ScheduleService.Api;

/// <summary>Limits how much one client asks, so that nobody takes the service away from the others.</summary>
internal sealed class ClientRateLimit(IOptions<ServiceOptions> options) : IRateLimiterPolicy<string>
{
    public const string Name = "client";
    private const int Ipv6NetworkBytes = 8;

    public Func<OnRejectedContext, CancellationToken, ValueTask> OnRejected { get; } = RejectAsync;

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        var settings = options.Value;
        return RateLimitPartition.GetTokenBucketLimiter(
            ClientOf(httpContext.Connection.RemoteIpAddress),
            _ => new()
            {
                TokenLimit = settings.RequestBurst,
                TokensPerPeriod = 1,
                ReplenishmentPeriod = TimeSpan.FromMinutes(1) / settings.RequestsPerMinute,
                QueueLimit = 0,
            });
    }

    // A client with IPv6 usually has a whole /64 network to itself.
    private static string ClientOf(IPAddress? address)
    {
        if (address is null)
        {
            return "local";
        }
        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4()
                .ToString();
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return Convert.ToHexString(
                address.GetAddressBytes(),
                offset: 0,
                length: Ipv6NetworkBytes);
        }
        return address.ToString();
    }

    private static async ValueTask RejectAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.HttpContext;
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            var seconds = (int) Math.Ceiling(retryAfter.TotalSeconds);
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }
        var problems = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new()
        {
            HttpContext = httpContext,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Detail = "Too many requests. The Retry-After header says when to go on.",
            },
        });
    }
}
