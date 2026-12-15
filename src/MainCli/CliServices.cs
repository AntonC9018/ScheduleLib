using Anton.Utilities.DependencyInjection.CommandDotNet;
using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using CommandDotNet.Execution;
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

    /// <summary>
    /// Populates the settings tree before a registered command is created. It is not part of building
    /// the container, so a failure here leaves the container to the host, which ends it after
    /// reporting the failure. Each container must run only one command, as in <see cref="CliHost"/>,
    /// because populating the tree again duplicates its nodes.
    /// </summary>
    public static Task<int> PopulateSettingsTree(CommandContext context, ExecutionDelegate next)
    {
        if (context.Services.GetOrDefault<InvocationScope>() is { } scope)
        {
            AppConfiguration.ConfigureLayeredConfig(scope.Services);
        }
        return next(context);
    }
}
