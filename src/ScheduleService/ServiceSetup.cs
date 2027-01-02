using System.Net;
using FmiWebsiteInterop;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using ScheduleService.Api;
using ScheduleService.Calendars;
using ScheduleService.Updates;
using ScheduleService.Webhooks;

namespace ScheduleService;

/// <summary>Puts the service together.</summary>
internal static class ServiceSetup
{
    private const string PublicCors = "public";
    private const string LiveHealthPath = "/health/live";
    private static readonly TimeSpan WebhookTimeout = TimeSpan.FromSeconds(10);

    // The sender lives as long as the service, and the address of a host can change.
    private static readonly TimeSpan WebhookConnectionLifetime = TimeSpan.FromMinutes(5);

    public static void AddScheduleService(this IServiceCollection services)
    {
        services.AddOptions<ServiceOptions>()
            .BindConfiguration(ServiceOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<FacultyClock>();
        services.AddSingleton<AcademicCalendar>();
        services.AddSingleton<LessonCalendar>();
        services.AddSingleton<CurrentTimetable>();
        services.AddSingleton<TimetableStore>();
        services.AddSingleton<SourceFiles>();
        services.AddSingleton<RefreshStatus>();
        services.AddSingleton<TimetableRefresher>();
        services.AddSingleton<WebhookSubscriptions>();
        services.AddSingleton<WebhookOutbox>();
        services.AddHttpClients();

        // The webhooks load first, because the first refresh can already have changes for them.
        services.AddHostedService<WebhookDispatcher>();
        services.AddHostedService<RefreshService>();
        services.AddApi();
    }

    private static void AddHttpClients(this IServiceCollection services)
    {
        services.AddHttpClient<FmiScheduleClient>();
        services.AddHttpClient<WebhookSender>(http =>
            {
                http.Timeout = WebhookTimeout;
            })
            .ConfigurePrimaryHttpMessageHandler(CreateWebhookHandler);
    }

    private static HttpMessageHandler CreateWebhookHandler()
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = WebhookConnectionLifetime,
        };
    }

    private static void AddApi(this IServiceCollection services)
    {
        services.AddSingleton<AnswerCache>();
        services.AddSingleton<LessonAnswers>();
        services.ConfigureHttpJsonOptions(json => ServiceJson.Configure(json.SerializerOptions));
        services.AddProblemDetails();
        services.AddExceptionHandler<RequestExceptionHandler>();
        services.AddOpenApi();
        services.AddRateLimiter(limiter => limiter.AddPolicy<string, ClientRateLimit>(ClientRateLimit.Name));
        services.AddCors(cors => cors.AddPolicy(PublicCors, AllowReading));
        services.AddHealthChecks()
            .AddCheck<TimetableHealthCheck>("timetable");
    }

    private static void AllowReading(CorsPolicyBuilder policy)
    {
        policy.AllowAnyOrigin();
        policy.WithMethods(HttpMethods.Get);
        policy.WithHeaders(HeaderNames.IfNoneMatch);
        policy.WithExposedHeaders(HeaderNames.ETag, HeaderNames.RetryAfter);
    }

    public static void UseScheduleService(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<ServiceOptions>>()
            .Value;
        Directory.CreateDirectory(options.DataDirectory);

        app.UseTrustedProxies(options.TrustedProxies);
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseWebPage();
        app.UseCors();
        app.UseRateLimiter();

        app.MapHealthChecks(
            LiveHealthPath,
            new()
            {
                Predicate = _ => false,
            });
        app.MapHealthChecks("/health/ready");

        app.MapOpenApi()
            .RequireRateLimiting(ClientRateLimit.Name);
        var api = app.MapGroup("/api/v1")
            .RequireRateLimiting(ClientRateLimit.Name);
        api.MapGroup("")
            .RequireCors(PublicCors)
            .AddEndpointFilter(AllowShortCachingAsync)
            .MapTimetable();
        api.MapWebhooks();
    }

    private static void UseWebPage(this WebApplication app)
    {
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            // Browsers ask whether a file has changed, so that all files are of the same version.
            OnPrepareResponse = context =>
            {
                var headers = context.Context.Response.Headers;
                headers.CacheControl = "no-cache";
            },
        });
    }

    private static async ValueTask<object?> AllowShortCachingAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var answer = await next(context);
        context.HttpContext.Response.Headers.CacheControl = AnswerCache.CacheControl;
        return answer;
    }

    private static void UseTrustedProxies(this WebApplication app, string[] proxies)
    {
        if (proxies.Length == 0)
        {
            return;
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,

            // Every hop has to be trusted, so their number doesn't matter.
            ForwardLimit = null,
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in proxies)
        {
            if (IPAddress.TryParse(proxy, out var address))
            {
                options.KnownProxies.Add(address);
                continue;
            }
            if (!System.Net.IPNetwork.TryParse(proxy, out var network))
            {
                throw new InvalidTrustedProxyException(proxy);
            }
            options.KnownIPNetworks.Add(network);
        }
        app.UseForwardedHeaders(options);
    }
}

public sealed class InvalidTrustedProxyException(string proxy)
    : Exception($"The trusted proxy '{proxy}' is neither an address nor a network.")
{
    public string Proxy { get; } = proxy;
}

/// <summary>Unhealthy until there is a timetable to serve.</summary>
internal sealed class TimetableHealthCheck(CurrentTimetable current) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var result = current.TryGet() is null
            ? HealthCheckResult.Unhealthy("The timetable hasn't been imported yet.")
            : HealthCheckResult.Healthy();
        return Task.FromResult(result);
    }
}
