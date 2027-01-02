using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using ScheduleService.Timetables;
using ScheduleService.Updates;
using ScheduleService.Webhooks;

namespace ScheduleService.Api;

/// <param name="Url">Where to post the changes.</param>
/// <param name="Groups">Only changes of these groups. Everything when there are no teachers either.</param>
/// <param name="Teachers">Only changes of these teachers.</param>
public sealed record NewWebhook(
    string Url,
    ImmutableArray<string>? Groups = null,
    ImmutableArray<string>? Teachers = null);

public sealed record WebhookAnswer(
    string Id,
    Uri Url,
    ImmutableArray<string> Groups,
    ImmutableArray<string> Teachers,
    DateTimeOffset CreatedAt);

/// <param name="Webhook">What was created.</param>
/// <param name="Secret">Signs the deliveries. It isn't shown again.</param>
public sealed record CreatedWebhookAnswer(WebhookAnswer Webhook, string Secret);

/// <summary>Management of webhooks, for the holder of the admin key.</summary>
public static class WebhookEndpoints
{
    private const int IdLength = 16;
    private const int SecretLength = 64;

    public static void MapWebhooks(this IEndpointRouteBuilder api)
    {
        var webhooks = api.MapGroup("/webhooks")
            .AddEndpointFilter(RequireAdminKeyAsync)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        webhooks.MapPost("/", CreateAsync)
            .WithSummary("Subscribe an address to changes of the timetable");
        webhooks.MapGet("/", GetAll)
            .WithSummary("All webhooks");
        webhooks.MapDelete("/{id}", DeleteAsync)
            .WithSummary("Remove a webhook together with what it hasn't received yet");
    }

    private static async ValueTask<object?> RequireAdminKeyAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        var options = httpContext.RequestServices.GetRequiredService<IOptions<ServiceOptions>>();
        if (string.IsNullOrEmpty(options.Value.AdminKey))
        {
            throw new WebhookManagementDisabledException();
        }

        var header = httpContext.Request.Headers[HeaderNames.Authorization]
            .ToString();
        var given = HashOf(header);
        var expected = HashOf($"Bearer {options.Value.AdminKey}");
        if (!CryptographicOperations.FixedTimeEquals(left: given, right: expected))
        {
            throw new InvalidAdminKeyException();
        }
        return await next(context);

        static byte[] HashOf(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
    }

    private static async Task<IResult> CreateAsync(
        NewWebhook request,
        CurrentTimetable current,
        WebhookSubscriptions subscriptions,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var index = current.Get().Index;
        var id = RandomNumberGenerator.GetHexString(IdLength, lowercase: true);
        var url = ParseUrl(request.Url);
        var secret = RandomNumberGenerator.GetHexString(SecretLength, lowercase: true);
        var groups = (request.Groups ?? []).Select(index.Group)
            .Select(group => group.Group.Name);
        var teachers = (request.Teachers ?? []).Select(index.Teacher)
            .Select(teacher => teacher.Name);
        var createdAt = time.GetUtcNow();
        var subscription = new WebhookSubscription(
            Id: id,
            url,
            Secret: secret,
            Groups: [.. groups],
            Teachers: [.. teachers],
            createdAt);
        await subscriptions.AddAsync(subscription, cancellationToken);
        var answer = new CreatedWebhookAnswer(Describe(subscription), subscription.Secret);
        return TypedResults.Created((string?) null, answer);
    }

    private static Uri ParseUrl(string text)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
        {
            return url;
        }
        throw new InvalidWebhookUrlException(text);
    }

    private static IEnumerable<WebhookAnswer> GetAll(WebhookSubscriptions subscriptions)
    {
        return subscriptions.All.Select(Describe);
    }

    private static async Task<IResult> DeleteAsync(
        string id,
        WebhookSubscriptions subscriptions,
        CancellationToken cancellationToken)
    {
        await subscriptions.RemoveAsync(id, cancellationToken);
        return TypedResults.NoContent();
    }

    private static WebhookAnswer Describe(WebhookSubscription subscription)
    {
        return new(
            Id: subscription.Id,
            Url: subscription.Url,
            Groups: subscription.Groups,
            Teachers: subscription.Teachers,
            CreatedAt: subscription.CreatedAt);
    }
}
