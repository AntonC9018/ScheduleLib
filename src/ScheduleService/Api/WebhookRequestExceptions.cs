namespace ScheduleService.Api;

public sealed class InvalidWebhookUrlException(string url)
    : RequestException($"'{url}' isn't an absolute http or https address.", StatusCodes.Status400BadRequest)
{
    public string Url { get; } = url;
}

public sealed class WebhookManagementDisabledException()
    : RequestException(
        "Webhooks can't be managed because the service has no admin key.",
        StatusCodes.Status403Forbidden);

public sealed class InvalidAdminKeyException()
    : RequestException(
        "Managing webhooks needs the admin key as a bearer token.",
        StatusCodes.Status401Unauthorized);
