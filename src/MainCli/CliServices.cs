using Anton.Utilities.DependencyInjection.CommandDotNet;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Microsoft.Extensions.DependencyInjection;

namespace ScheduleLib.Cli;

public static class CliServices
{
    /// <summary>
    /// Commands added here get their services from the invocation scope. CommandDotNet creates the
    /// others, which build containers of their own until they move to scope plans (#247).
    /// </summary>
    public static void Configure(IServiceCollection services, CliRun run)
    {
        AppConfiguration.ConfigureServices(services);
        services.AddSingleton(run);
        CliRuntime.AddCliServices(services);
        ResolvedSettings.AddScopeValues(services);
        services.AddArguments<SettingsArguments, SettingsSelection>(x => SettingsSelection.From(x));
        ScheduleSourceSelection.AddScopeValues(services);
        services.AddArguments<SourceArguments, ScheduleSourceSelection>(ScheduleSourceSelection.From);
        QueryLessonsWorkflow.Register(services);
        QueryFreeHoursWorkflow.Register(services);
        services.AddCommand<QueryLessonsCommand>();
        services.AddCommand<QueryFreeHoursCommand>();
    }

    /// <summary>Builds the root container and populates its settings tree.</summary>
    public static ServiceProvider BuildRoot(IServiceCollection services)
    {
        var root = AppConfiguration.BuildServiceProvider(services);
        try
        {
            AppConfiguration.ConfigureLayeredConfig(root);
            return root;
        }
        catch (Exception failure)
        {
            EndAfterFailure(root, failure);
            throw;
        }
    }

    private static void EndAfterFailure(ServiceProvider root, Exception failure)
    {
        try
        {
            // Some services end only asynchronously, and the container is built synchronously.
            root.DisposeAsync()
                .AsTask()
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception teardown)
        {
            throw CleanupAfterFailureException.Create(failure, [teardown]);
        }
    }
}
