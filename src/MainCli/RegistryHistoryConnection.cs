using Anton.LayeredData.Retrieval;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Microsoft.Extensions.Logging.Abstractions;
using ScheduleLib.Application.Core;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Scraping.Common.Config;

namespace ScheduleLib.Cli;

public interface IRegistryHistoryProvider
{
    Task<IReadOnlyList<RegistryHistoryYearSummary>> Discover(string? year, CancellationToken token);
}

public interface IRegistryHistoryTopicsProvider
{
    Task<RegistryHistoryTopicsAnalysis> DiscoverTopics(CancellationToken token);
}

internal sealed class RegistryHistoryProvider(RegistryHistoryClient client)
    : IRegistryHistoryProvider, IRegistryHistoryTopicsProvider
{
    private static readonly Uri Index = new(RegistryScraping.BaseUrl + "LessonAttendance");

    public Task<IReadOnlyList<RegistryHistoryYearSummary>> Discover(string? year, CancellationToken token) =>
        new RegistryHistoryReader(client.Http, Index).Discover(year, token);

    public Task<RegistryHistoryTopicsAnalysis> DiscoverTopics(CancellationToken token) =>
        new RegistryHistoryTopicsReader(client.Http, Index).Discover(token);
}

/// <summary>A signed-in, read-only registry transport.</summary>
internal sealed record RegistryHistoryClient(HttpClient Http);

/// <summary>
/// Reading history needs no schedule, writes no token cache and logs nothing, because every page may
/// contain private data.
/// </summary>
internal sealed class RegistryHistoryConnector(
    CredentialsResolver<BuiltRegistryConfig> credentialsResolver,
    DataProvider<BuiltRegistryConfig> registryConfig,
    ScopeResources resources) : IInitializer<RegistryHistoryClient>
{
    public async ValueTask<RegistryHistoryClient> InitializeAsync(CancellationToken cancellationToken)
    {
        // A single destination-wide lease covers login and all reads, regardless of account/profile.
        resources.AddAsyncDisposable(
            await LocalFileLock.Acquire(RegistryLockFiles.Path("registry-history-global.lock"), cancellationToken));
        var signIn = new SiteSignIn("Registry", NullLogger.Instance);
        var credentials = signIn.FindCredentials(credentialsResolver);
        var context = await RegistryScraping.CreateHistoryContext(
            credentials,
            cancellationToken,
            registryConfig.Get()?.HttpCallDelay ?? BuiltRegistryConfig.DefaultHttpCallDelay);
        resources.AddDisposable(context);
        return new(context.HttpClient);
    }
}
