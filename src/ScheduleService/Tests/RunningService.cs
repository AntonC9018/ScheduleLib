using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FmiWebsiteInterop;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ScheduleService.Updates;
using ScheduleService.Webhooks;

namespace ScheduleService.Tests;

/// <summary>
/// The whole service with a fake website, subscriber and clock. Time passes only when a test says so.
/// </summary>
internal sealed class RunningService : IAsyncDisposable
{
    public const string AddressHeader = "X-Test-Address";
    public const string AdminKey = "an admin key for tests";

    // A Tuesday of an odd week, 11:30 in Chișinău.
    private static readonly DateTimeOffset DefaultNow = new(
        year: 2026,
        month: 9,
        day: 22,
        hour: 8,
        minute: 30,
        second: 0,
        offset: TimeSpan.Zero);

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private readonly WebApplicationFactory<Program> _baseFactory = new();
    private readonly WebApplicationFactory<Program> _factory;

    public RunningService(
        string dataDirectory,
        FakeWebsite website,
        Action<Dictionary<string, string?>>? configure = null)
    {
        Website = website;
        var settings = new Dictionary<string, string?>
        {
            ["DataDirectory"] = dataDirectory,
            ["AdminKey"] = AdminKey,
            ["RequestBurst"] = "1000",
        };
        configure?.Invoke(settings);
        _factory = _baseFactory.WithWebHostBuilder(host =>
        {
            foreach (var (name, value) in settings)
            {
                host.UseSetting($"{ServiceOptions.Section}:{name}", value);
            }
            host.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Time);
                services.AddSingleton<IStartupFilter, ClientAddressFilter>();
                services.AddHttpClient<FmiScheduleClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => Website);
                services.AddHttpClient<WebhookSender>()
                    .ConfigurePrimaryHttpMessageHandler(() => Subscriber);
            });
        });
    }

    /// <summary>The test server has no connections, so a header says where a request comes from.</summary>
    private sealed class ClientAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use((context, rest) =>
                {
                    if (context.Request.Headers[AddressHeader] is [{ } address])
                    {
                        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
                    }
                    return rest(context);
                });
                next(app);
            };
        }
    }

    public FakeTimeProvider Time { get; } = new(DefaultNow);
    public FakeWebsite Website { get; }
    public FakeSubscriber Subscriber { get; } = new();
    public HttpClient Client => field ??= _factory.CreateClient();
    public IServiceProvider Services => _factory.Services;

    public static async Task<RunningService> StartAsync(
        string dataDirectory,
        Action<Dictionary<string, string?>>? configure = null)
    {
        var service = new RunningService(
            dataDirectory,
            new FakeWebsite(),
            configure);
        _ = service.Client;
        await service.WaitForCheckAsync();
        return service;
    }

    /// <summary>Waits for the check of the website that is due at the current fake time.</summary>
    public async Task WaitForCheckAsync()
    {
        var status = Services.GetRequiredService<RefreshStatus>();
        var now = Time.GetUtcNow();
        await WaitUntilAsync(() => status.LastCheckedAt == now);
    }

    public async Task PassAsync(TimeSpan time)
    {
        // The services can still be on their way to wait for the clock.
        await Task.Delay(TimeSpan.FromMilliseconds(100));
        Time.Advance(time);
    }

    public static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(Patience);
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }
    }

    public async Task<T> GetAsync<T>(string path)
    {
        var answer = await Client.GetFromJsonAsync<T>(path, ServiceJson.Options);
        return Assert.IsAssignableFrom<T>(answer);
    }

    public async Task<HttpResponseMessage> SendAsAdminAsync(
        HttpMethod method,
        string path,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AdminKey);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        return await Client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _baseFactory.DisposeAsync();
    }
}
