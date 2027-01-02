namespace ScheduleService;

/// <summary>A request that the service can't answer, with the HTTP status that says why.</summary>
public abstract class RequestException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
