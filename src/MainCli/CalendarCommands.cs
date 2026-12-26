using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.ScopedConfigs;
using CommandDotNet;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;

namespace ScheduleLib.Cli;

public sealed partial class Commands
{
    [Subcommand] public CalendarCommands? Calendar { get; set; }
}

[Command(
    "calendar",
    Description = "Preview or apply named Google Calendar replacement using provisioned authorization.")]
public sealed class CalendarCommands
{
    [Subcommand] public CalendarSyncCommand? Sync { get; set; }
}

[Command(
    "sync",
    Description =
        "Preview the configured teacher's filtered recurring events and calendar/ID replacement. --apply recomputes current state and replaces the first calendar with the configured name. Requires auth login google; never opens consent.")]
public sealed class CalendarSyncCommand(ScopeForkFactory<CalendarSyncWorkflow> workflows, CliRun run)
{
    private static readonly GoogleFailureMessages Messages = new()
    {
        Timeout = "Calendar request timed out or was interrupted before application.",
        Network = "Calendar remote state request failed. Check the connection.",
        Busy = "Another calendar operation owns this account/destination.",
        Access = "Calendar inputs or local lock state are inaccessible.",
        Rejected = "Google Calendar rejected the remote state request.",
        Unexpected = "Calendar synchronization failed before application.",
        Io = "Could not read calendar inputs or remote state.",
        IncludeIoDetails = false,
    };

    [DefaultCommand]
    public async Task<int> Run(
        SourceArguments source,
        SettingsArguments settings,
        ResultArguments resultArgs,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        using var context = run.CreateContext(
            "calendar sync",
            resultArgs,
            cancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        var sync = new RemoteRun<CalendarSyncResult>(context, apply.Apply);
        var (exit, errors) = await sync.Execute(
            workflows,
            workflow => workflow.Run(sync, context.Cancellation.Token),
            error => CliRemoteFailure.ClassifyGoogle(
                error,
                context,
                settings.Profile,
                Messages));
        var data = sync.Result;
        return context.Finish(new CliCompletion<CalendarSyncResult?>(
            exit,
            errors,
            data)
        {
            Summary = Summary(data),
            ActionMessages = PlannedActions(data),
            Warnings = data?.Warnings ?? [],
            Status = CliCommandContext.Status(exit, sync.SuccessStatus),
            RenderHuman = status =>
            {
                if (data is not null)
                {
                    context.Output.WriteHuman($"{status}: {data.Account} / {data.CalendarName}");
                }
            },
        });
    }

    private static object? Summary(CalendarSyncResult? data)
    {
        if (data is null)
        {
            return null;
        }

        return new
        {
            data.Account,
            data.CalendarName,
            replacedCalendarId = data.ReplacedCalendar?.Id,
            data.CreatedCalendarId,
            desiredCount = data.DesiredEvents.Count,
            deletedCount = data.DeletedEvents.Count,
            outcomeCount = data.Outcomes.Count,
        };
    }

    private static ICliMessage[] PlannedActions(CalendarSyncResult? data)
    {
        if (data is null)
        {
            return [];
        }

        var actions = new List<ICliMessage>();
        if (data.ReplacedCalendar is { } calendar)
        {
            actions.Add(new CalendarDeleteAction(calendar.Id, data.DeletedEvents.Count));
        }
        actions.Add(new CalendarCreateAction(data.CalendarName));
        actions.Add(new CalendarCreateEventsAction(data.DesiredEvents.Count));
        return actions.ToArray();
    }
}

/// <summary>Checks the calendar settings, and loads the schedule only when they allow the synchronization.</summary>
public sealed class CalendarSyncWorkflow(
    ResolvedSettings settings,
    ScopeForkFactory<TeacherCalendarSync> calendars)
{
    public Task Run(RemoteRun<CalendarSyncResult> sync, CancellationToken cancellationToken)
    {
        CheckSettings();
        return calendars.RunAsync(
            _ => { },
            calendar => calendar.Run(sync, cancellationToken),
            cancellationToken);
    }

    private void CheckSettings()
    {
        if (settings.Profile is null)
        {
            throw new TeacherProfileRequiredException();
        }

        var configured = settings.Get(GoogleCalendarConfig.Key);
        if (configured?.Credentials is null)
        {
            throw new CalendarCredentialsMissingException();
        }

        if (configured.CalendarName?.Equals("primary", StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new PrimaryCalendarReplacementException();
        }
    }
}

public sealed class TeacherCalendarSync(
    ResolvedSettings settings,
    TeacherLayerConfig teacher,
    LookupFacade lookup,
    DataProvider<BuiltGoogleCalendarConfig> calendarConfig,
    UpdateLessonsInGoogleCalendarTaskHandler events,
    IGoogleConnector<BuiltGoogleCalendarConfig, ICalendarSyncProvider> connector)
{
    public async Task Run(RemoteRun<CalendarSyncResult> sync, CancellationToken cancellationToken)
    {
        var config = calendarConfig.Get() ?? throw new CalendarConfigurationMissingException();
        if (TeacherProfileScheduleLookup.Find(lookup, teacher.RequireTeacherName()) is null)
        {
            throw new ProfileAbsentFromScheduleException(settings.Profile);
        }

        var desired = events.BuildDesiredEvents(cancellationToken);
        using var provider = await connector.Connect(config, cancellationToken);
        try
        {
            // Planning (reads) completes before mutations; the plan, the read selection and each
            // applied outcome stream as produced with stable plan-order ids.
            sync.Result = await CalendarSync.Run(
                provider,
                name: config.CalendarName,
                desired,
                sync.Apply,
                cancellationToken,
                profile: settings.Profile,
                onOutcome: sync.Stream);
        }
        catch (CalendarStreamingException error)
        {
            sync.Result = error.PartialResult;
        }
    }
}

public sealed class CalendarCredentialsMissingException()
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        "Google Calendar credentials are not configured for this profile.");

public sealed class PrimaryCalendarReplacementException()
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        "Primary calendars cannot be replaced; configure a named secondary calendar.");

public sealed class CalendarConfigurationMissingException()
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        "Google Calendar configuration is missing for this profile.");
