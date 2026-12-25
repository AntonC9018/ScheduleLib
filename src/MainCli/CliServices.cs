using Anton.Utilities.DependencyInjection.CommandDotNet;
using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using CommandDotNet.Execution;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScheduleLib.Application.Config;

namespace ScheduleLib.Cli;

public static class CliServices
{
    /// <summary>The one container of an invocation; its commands are created from the invocation scope.</summary>
    public static void Configure(IServiceCollection services, CliRun run)
    {
        AppConfiguration.ConfigureServices(services);
        services.AddSingleton(run);
        CliLogging.Register(services);
        GoogleAuthentication.Register(services);
        ResolvedSettings.AddScopeValues(services);
        services.AddArguments<SettingsArguments, SettingsSelection>(x => SettingsSelection.From(x));
        ScheduleSourceSelection.AddScopeValues(services);
        services.AddArguments<SourceArguments, ScheduleSourceSelection>(ScheduleSourceSelection.From);
        QueryLessonsWorkflow.Register(services);
        QueryFreeHoursWorkflow.Register(services);
        services.AddCommand<QueryLessonsCommand>();
        services.AddCommand<QueryFreeHoursCommand>();
        AddExports(services);
        AddGoogle(services);
        AddRegistry(services);
        AddAuthorization(services);
        AddConfig(services);
    }

    private static void AddConfig(IServiceCollection services)
    {
        services.AddSingleton<SettingsEditor>();
        services.AddScoped<ConfigReader>();
        services.AddScoped<ConfigWriter>();
        services.AddCommand<ConfigShowCommand>();
        services.AddCommand<ConfigGetCommand>();
        services.AddCommand<ConfigValidateCommand>();
        services.AddCommand<ConfigProfilesCommand>();
        services.AddCommand<ConfigSetCommand>();
        services.AddCommand<ConfigUnsetCommand>();
        services.AddCommand<ConfigRemoveCommand>();
        services.AddCommand<ConfigClearCommand>();
    }

    private static void AddAuthorization(IServiceCollection services)
    {
        services.AddScoped<GoogleAuthorization>();
        // Client secrets that name a configuration section are looked up for the current teacher.
        services.AddHiddenNeeds<GoogleAuthorization, CurrentUserNameProvider>();
        services.AddSingleton(sp =>
            new MicrosoftAuthentication(logger: sp.GetRequiredService<ILogger<MicrosoftAuthentication>>()));
        services.AddSingleton<IMicrosoftClientSource, MicrosoftClientSource>();
        services.AddScoped<MicrosoftAuthorization>();
        services.AddScoped<AuthRunner>();
        services.AddCommand<AuthLoginCommand>();
        services.AddCommand<AuthStatusCommand>();
        services.AddCommand<AuthLogoutCommand>();
    }

    private static void AddRegistry(IServiceCollection services)
    {
        services.AddInitialized<IRegistryConnection, RegistryConnector>();
        // A navigator finds the schedule and its lookups through the service provider.
        services.AddHiddenNeeds<RegistryConnector, LoadedSchedule>();
        services.AddSingleton<IRegistryAccountLock, RegistryAccountLock>();
        services.AddScoped<IRegistryLessonPlanner, RegistryLessonPlanner>();
        services.AddCommand<RegistrySyncCommand>();
        services.AddCommand<RegistryCleanupIntakeLabsCommand>();

        services.AddScoped<IMoodleConnector, MoodleConnector>();
        services.AddScoped<IRegistryGradePlanner, RegistryGradePlanner>();
        services.AddCommand<RegistryImportGradesCommand>();

        services.AddInitialized<RegistryHistoryClient, RegistryHistoryConnector>();
        services.AddScoped<IRegistryHistoryProvider, RegistryHistoryProvider>();
        services.AddScoped<IRegistryHistoryTopicsProvider, RegistryHistoryProvider>();
        services.AddCommand<RegistryHistoryCommand>();
        services.AddCommand<RegistryHistoryTopicsCommand>();
    }

    private static void AddGoogle(IServiceCollection services)
    {
        services.AddScoped<IGoogleConnector<BuiltGoogleDriveConfig, IDriveSyncProvider>, GoogleDriveConnector>();
        services
            .AddScoped<IGoogleConnector<BuiltGoogleCalendarConfig, ICalendarSyncProvider>, GoogleCalendarConnector>();
        services.AddScoped<DriveBundle>();
        services.AddCommand<DrivePublishCommand>();
        services.AddCommand<CalendarSyncCommand>();
    }

    private static void AddExports(IServiceCollection services)
    {
        services.AddScoped<LatestPeriodExport>();
        services.AddCommand<ExportTeachersExcelCommand>();
        services.AddCommand<ExportFreeRoomsCommand>();
        services.AddCommand<ExportPdfCommand>();
        services.AddCommand<ExportIcsCommand>();
        services.AddCommand<ExportLabDeadlinesCommand>();
        services.AddCommand<ExportPreDefenseCommand>();
        services.AddCommand<ExportWebsiteSchedulesCommand>();
        services.AddCommand<ExportWebsiteThesesCommand>();
    }

    /// <summary>
    /// Populates the settings tree before a registered command is created. It is not part of building
    /// the container, so a failure here leaves the container to the host, which ends it after
    /// reporting the failure.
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
