using System.Collections.Immutable;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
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
    private const long MaxRequestBytes = 16 * 1024;
    private const string KeyScheme = "Bearer";

    public static void MapWebhooks(this IEndpointRouteBuilder api)
    {
        var webhooks = api.MapGroup("/webhooks")
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        webhooks.MapPost("/", CreateAsync)
            .WithSummary("Subscribe an address to changes of the timetable");
        webhooks.MapGet("/", GetAll)
            .WithSummary("All webhooks");
        webhooks.MapDelete("/{id}", DeleteAsync)
            .WithSummary("Remove a webhook together with what it hasn't received yet");
        ((IEndpointConventionBuilder) webhooks).Add(RequireAdminKey);
    }

    /// <summary>
    /// An endpoint filter would run only after the body is read, so anyone could send bodies to read.
    /// </summary>
    private static void RequireAdminKey(EndpointBuilder endpoint)
    {
        var answer = endpoint.RequestDelegate!;
        endpoint.RequestDelegate = async httpContext =>
        {
            CheckAdminKey(httpContext);
            await answer(httpContext);
        };
    }

    private static void CheckAdminKey(HttpContext httpContext)
    {
        var options = httpContext.RequestServices.GetRequiredService<IOptions<ServiceOptions>>();
        if (options.Value.AdminKey is not { } adminKey)
        {
            throw new WebhookManagementDisabledException();
        }

        var given = HashOf(FindGivenKey(httpContext.Request) ?? "");
        var expected = HashOf(adminKey);
        if (!CryptographicOperations.FixedTimeEquals(left: given, right: expected))
        {
            throw new InvalidAdminKeyException();
        }

        static byte[] HashOf(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
    }

    private static string? FindGivenKey(HttpRequest request)
    {
        var header = request.Headers[HeaderNames.Authorization]
            .ToString();
        if (!AuthenticationHeaderValue.TryParse(header, out var authorization))
        {
            return null;
        }
        if (!authorization.Scheme.Equals(KeyScheme, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return authorization.Parameter;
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
        var groups = NamesOf("groups", request.Groups)
            .Select(index.Group)
            .Select(group => group.Group.Name)
            .Distinct();
        var teachers = NamesOf("teachers", request.Teachers)
            .Select(index.Teacher)
            .Select(teacher => teacher.Name)
            .Distinct();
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
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url))
        {
            throw new InvalidWebhookUrlException(text);
        }
        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidWebhookUrlException(text);
        }
        return url;
    }

    private static ImmutableArray<string> NamesOf(string parameter, ImmutableArray<string>? names)
    {
        ImmutableArray<string?> given = [.. names ?? []];
        if (given.Contains(null))
        {
            throw new InvalidParameterException(parameter: parameter, problem: "has to be a list of names");
        }
        return names ?? [];
    }

    private static IEnumerable<WebhookAnswer> GetAll(WebhookSubscriptions subscriptions)
    {
        return subscriptions.All.Select(Describe);
    }

    private static async Task<IResult> DeleteAsync(
        string id,
        WebhookSubscriptions subscriptions,
        WebhookOutbox outbox,
        CancellationToken cancellationToken)
    {
        await subscriptions.RemoveAsync(id, cancellationToken);
        outbox.RemoveAllFor(subscriptionId: id);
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
