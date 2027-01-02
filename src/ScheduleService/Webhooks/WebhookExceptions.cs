namespace ScheduleService.Webhooks;

public sealed class UnknownWebhookException(string id)
    : RequestException($"There is no webhook '{id}'.", StatusCodes.Status404NotFound)
{
    public string Id { get; } = id;
}
