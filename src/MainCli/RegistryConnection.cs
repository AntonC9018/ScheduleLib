using Anton.Utilities.DependencyInjection.ScopePlans;
using Microsoft.Extensions.Logging;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Scraping.Common.Config;

namespace ScheduleLib.Cli;

public sealed record RegistryDestination(string Account, string Destination);

/// <summary>A signed-in registry account, identified independently of the selected teacher alias.</summary>
public interface IRegistryConnection
{
    RegistryDestination Target { get; }

    OnlineRegistryNavigator CreateNavigator(CancellationToken token);
}

internal sealed class RegistryConnection(
    RegistryScrapingContext context,
    RegistryDestination target,
    IServiceProvider services) : IRegistryConnection
{
    public RegistryDestination Target => target;

    public OnlineRegistryNavigator CreateNavigator(CancellationToken token) => context.Navigator(services, token);
}

/// <summary>
/// Signs in once the schedule is loaded, since navigating the registry matches it against the schedule.
/// </summary>
internal sealed class RegistryConnector(
    CredentialsResolver<BuiltRegistryConfig> credentialsResolver,
    ILogger<RegistryAuthenticationException> logger,
    ScopeResources resources,
    IServiceProvider services) : IInitializer<IRegistryConnection>
{
    public async ValueTask<IRegistryConnection> InitializeAsync(CancellationToken cancellationToken)
    {
        var signIn = new SiteSignIn("Registry", logger);
        var credentials = signIn.FindCredentials(credentialsResolver);
        var context = await signIn.Connect(() => RegistryScrapingContext.Create(
            services,
            credentials,
            cancellationToken));
        resources.AddDisposable(context);
        var target = new RegistryDestination(Account: credentials.Login, Destination: RegistryScraping.BaseUrl);
        return new RegistryConnection(
            context,
            target,
            services);
    }
}
