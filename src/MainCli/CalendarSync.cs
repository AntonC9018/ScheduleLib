using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;
using Event = Google.Apis.Calendar.v3.Data.Event;

namespace ScheduleLib.Cli;

public sealed record CalendarDestination(string Id, string Summary, bool Primary);

public sealed record CalendarEventIdentity(string Id, string? Summary);

public sealed record CalendarActionOutcome(
    CalendarActionKind Action,
    string? CalendarId,
    string? EventId,
    ActionState State,
    int? DesiredEventIndex = null);

public sealed record CalendarSyncResult(
    string Account,
    string CalendarName,
    CalendarDestination? ReplacedCalendar,
    IReadOnlyList<CalendarEventIdentity> DeletedEvents,
    IReadOnlyList<Event> DesiredEvents,
    string? CreatedCalendarId,
    IReadOnlyList<CalendarActionOutcome> Outcomes,
    int ExitCode,
    string[] Errors,
    string[] Warnings) : IRemoteSyncResult;

/// <summary>Mutations execute once: a failed response may conceal a successful remote create.</summary>
public interface ICalendarSyncProvider : IDisposable
{
    Task<string> GetAccount(CancellationToken token);
    Task<IReadOnlyList<CalendarDestination>> ListCalendars(CancellationToken token);
    Task<IReadOnlyList<CalendarEventIdentity>> ListEvents(string calendarId, CancellationToken token);
    Task DeleteCalendar(string calendarId, CancellationToken token);
    Task<string> CreateCalendar(string summary, CancellationToken token);

    Task<string> CreateEvent(
        string calendarId,
        Event desired,
        CancellationToken token);
}

/// <summary>
/// A rendering/output failure after a completed remote mutation. The remote
/// outcome already recorded in <see cref="PartialResult"/> must not be retried
/// or reclassified; callers stop further mutations and report it as-is.
/// </summary>
public sealed class CalendarStreamingException(CalendarSyncResult PartialResult, Exception? Inner = null)
    : CliOutputStreamingException("Calendar output streaming failed.", Inner)
{
    public CalendarSyncResult PartialResult { get; } = PartialResult;
}

public static class CalendarSync
{
    // Uses the name instead of the calendar ID, because a sync replaces the calendar and its ID.
    public static string LockPath(
        string root,
        string account,
        string name)
    {
        var payload = $"{account}\n{name}";
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        var hashHex = Convert.ToHexString(hashBytes);
        var lockFileName = $"{hashHex}.lock";
        return Path.Combine(root, lockFileName);
    }

    private static string DefaultLockRoot()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScheduleLib",
            "remote-locks",
            "calendar");
    }

    public static async Task<CalendarSyncResult> Run(
        ICalendarSyncProvider provider,
        string name,
        IReadOnlyList<Event> desired,
        bool apply,
        CancellationToken token,
        string? lockRoot = null,
        string? profile = null,
        Action<CalendarReport>? onOutcome = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Primary calendars cannot be replaced; configure a named secondary calendar.");
        }

        if (name.Equals("primary", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Primary calendars cannot be replaced; configure a named secondary calendar.");
        }

        var account = await provider.GetAccount(token);

        await using var lease = apply
            ? await LocalFileLock.Acquire(
                LockPath(
                    root: lockRoot ?? DefaultLockRoot(),
                    account: account,
                    name: name),
                token)
            : null;
        // Every invocation recomputes. Apply reads the current destination only after owning its lock.
        var calendars = await provider.ListCalendars(token);
        var existing = calendars.FirstOrDefault(x => x.Summary == name);

        if (existing?.Primary == true || existing?.Id == account || existing?.Id == "primary")
        {
            throw new ArgumentException("The matching destination is the primary calendar; replacement is prohibited.");
        }

        var deleted = existing is null ? [] : await provider.ListEvents(existing.Id, token);
        var warnings = new List<string>
        {
            "Replacement creates a new calendar ID and new event IDs; no rollback is provided.",
        };
        if (desired.Count == 0)
        {
            warnings.Add("No desired events: apply still replaces the calendar with an empty calendar.");
        }

        if (calendars.Count(x => x.Summary == name) > 1)
        {
            warnings.Add(
                "Multiple calendars share this name; only the first matching calendar is replaced, preserving existing behavior.");
        }

        var outcomes = new List<CalendarActionOutcome>();
        string? created = null;
        // Stable plan-order ids shared by preview and apply and by each action's
        // planned record and its later terminal transition.
        var plan = new List<CalendarPlanStep>();
        if (existing is not null)
        {
            var deleteStepId = plan.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            plan.Add(new(
                Id: deleteStepId,
                Action: CalendarActionKind.DeleteCalendar,
                CalendarId: existing.Id,
                DesiredEventIndex: null));
        }

        var createStepId = plan.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        plan.Add(new(
            Id: createStepId,
            Action: CalendarActionKind.CreateCalendar,
            CalendarId: null,
            DesiredEventIndex: null));
        for (var planIndex = 0; planIndex < desired.Count; planIndex++)
        {
            var eventStepId = plan.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            plan.Add(new(
                Id: eventStepId,
                Action: CalendarActionKind.CreateEvent,
                CalendarId: null,
                DesiredEventIndex: planIndex));
        }

        void Report<TMessage>(
            string id,
            ActionState status,
            object? item,
            TMessage human) where TMessage : struct, ICliMessage
        {
            try
            {
                onOutcome?.Invoke(new CalendarReport(
                    Id: id,
                    Status: status,
                    item,
                    human));
            }
            catch (CliOutputStreamingException ex)
            {
                throw StreamingFailure(ex);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var streamingError = new GeneralCliOutputStreamingException("Calendar output streaming failed.", ex);
                throw StreamingFailure(streamingError);
            }
        }

        CalendarStreamingException StreamingFailure(Exception inner)
        {
            int exit = RemoteSyncOutcomes.StreamingFailureExit(outcomes.Select(x => x.State));
            string[] errors =
            [
                "Output streaming failed. Completed actions remain applied; inspect the destination before another apply.",
            ];
            var partialResult = Result(
                exit,
                errors,
                reportRemaining: false);
            return new(partialResult, inner);
        }

        void ReportPlanned(CalendarPlanStep step)
        {
            var outcome = new CalendarActionOutcome(
                Action: step.Action,
                CalendarId: step.CalendarId,
                EventId: null,
                State: ActionState.Planned,
                step.DesiredEventIndex);
            Report(
                id: step.Id,
                status: outcome.State,
                outcome,
                new CalendarActionMessage(outcome));
        }

        void AddOutcome(CalendarActionOutcome outcome)
        {
            // The completed remote outcome is recorded before rendering so a
            // rendering failure cannot change it or trigger another mutation.
            outcomes.Add(outcome);
            var stepId = PlanId(outcome);
            Report(
                id: stepId,
                status: outcome.State,
                outcome,
                new CalendarActionMessage(outcome));
        }

        string PlanId(CalendarActionOutcome outcome)
        {
            foreach (var step in plan)
            {
                if (step.Action == outcome.Action && step.DesiredEventIndex == outcome.DesiredEventIndex)
                {
                    return step.Id;
                }
            }
            return outcomes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        // Selection content streams as items in both modes; the final summary
        // keeps counts only and never repeats these arrays.
        foreach (var step in plan)
        {
            ReportPlanned(step);
        }

        static string? FormatCalendarTimestamp(DateTimeOffset? value) =>
            value?.ToString("o", System.Globalization.CultureInfo.InvariantCulture);

        for (var deletedIndex = 0; deletedIndex < deleted.Count; deletedIndex++)
        {
            var identity = deleted[deletedIndex];
            var deletedIndexText = deletedIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var deletedId = $"deleted-{deletedIndexText}";
            Report(
                id: deletedId,
                status: ActionState.Completed,
                identity,
                new CalendarDeletedEventMessage(Id: identity.Id, Summary: identity.Summary));
        }
        for (var index = 0; index < desired.Count; index++)
        {
            var ev = desired[index];

            string desiredEventIndexText = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string desiredEventId = $"desired-{desiredEventIndexText}";
            Report(
                id: desiredEventId,
                status: ActionState.Completed,
                new
                {
                    index,
                    summary = ev.Summary,
                    start = FormatCalendarTimestamp(ev.Start?.DateTimeDateTimeOffset),
                    end = FormatCalendarTimestamp(ev.End?.DateTimeDateTimeOffset),
                    recurrence = ev.Recurrence,
                },
                new CalendarDesiredEventMessage(
                    index,
                    ev.Summary,
                    Start: ev.Start?.DateTimeDateTimeOffset,
                    End: ev.End?.DateTimeDateTimeOffset,
                    (ev.Recurrence ?? []).ToImmutableArray()));
        }
        if (!apply)
        {
            return Result(CliExit.Success, []);
        }

        var action = CalendarActionKind.DeleteCalendar;
        string? eventId = null;
        var attempted = false;
        int? desiredIndex = null;

        try
        {
            if (existing is not null)
            {
                token.ThrowIfCancellationRequested();
                attempted = true;
                await provider.DeleteCalendar(existing.Id, token);
                AddOutcome(new CalendarActionOutcome(
                    Action: action,
                    CalendarId: existing.Id,
                    EventId: null,
                    State: ActionState.Completed));
            }
            action = CalendarActionKind.CreateCalendar;
            attempted = false;
            token.ThrowIfCancellationRequested();
            attempted = true;
            created = await provider.CreateCalendar(name, token);
            if (string.IsNullOrWhiteSpace(created))
            {
                throw new IOException("Calendar create returned no identity.");
            }

            AddOutcome(new CalendarActionOutcome(
                Action: action,
                CalendarId: created,
                EventId: null,
                State: ActionState.Completed));
            for (var index = 0; index < desired.Count; index++)
            {
                var ev = desired[index];
                desiredIndex = index;
                action = CalendarActionKind.CreateEvent;
                eventId = null;
                attempted = false;
                token.ThrowIfCancellationRequested();
                attempted = true;
                eventId = await provider.CreateEvent(
                    created,
                    ev,
                    token);
                if (string.IsNullOrWhiteSpace(eventId))
                {
                    throw new IOException("Event create returned no identity.");
                }

                AddOutcome(new CalendarActionOutcome(
                    Action: action,
                    CalendarId: created,
                    EventId: eventId,
                    State: ActionState.Completed,
                    desiredIndex));
            }
            return Result(CliExit.Success, []);
        }
        catch (CliOutputStreamingException)
        {
            // Rendering already recorded the completed remote outcome above; it
            // must not be reclassified as uncertain/failed or retried.
            throw;
        }
        catch (Exception error) when (RemoteSyncOutcomes.IsCancellationTransportError(token, error))
        {
            AddCurrentOutcome(RemoteSyncOutcomes.InterruptedState(attempted, ActionState.NotAttempted));
            return Result(
                CliExit.Cancelled,
                [
                    "Cancelled. Any uncertain action may have completed remotely; inspect the destination before another apply.",
                ]);
        }
        catch (Google.Apis.Auth.OAuth2.Responses.TokenResponseException e)
            when (GoogleTokenErrors.RequiresLogin(e))
        {
            return AuthenticationFailure();
        }
        // A refresh failure, including a provider response that keeps the grant, precedes sending.
        catch (Exception e) when (e is GooglePreSendTransportException
                                      or Google.Apis.Auth.OAuth2.Responses.TokenResponseException)
        {
            var effects = AnyCompleted();
            AddCurrentOutcome(ActionState.Failed);
            return Result(
                CliExit.AfterEffects(CliExit.IoFailure, effects),
                [RemoteSyncOutcomes.CredentialRefreshTransportError]);
        }
        catch (AuthenticationRequiredException)
        {
            return AuthenticationFailure();
        }
        catch (Google.GoogleApiException e) when (RemoteSyncOutcomes.IsUnauthorized(e))
        {
            return AuthenticationFailure();
        }
        catch (Google.GoogleApiException e) when (RemoteSyncOutcomes.IsRejected(e))
        {
            var effects = AnyCompleted();
            AddCurrentOutcome(ActionState.Failed);
            return Result(
                CliExit.AfterEffects(CliExit.IoFailure, effects),
                ["Google Calendar rejected the action; it was not retried. Completed actions remain applied."]);
        }
        catch (Exception)
        {
            AddCurrentOutcome(RemoteSyncOutcomes.InterruptedState(attempted, ActionState.Failed));
            var effects = RemoteSyncOutcomes.AnyRemoteEffect(outcomes.Select(x => x.State));
            return Result(
                CliExit.AfterEffects(CliExit.IoFailure, effects),
                [
                    "Calendar application failed. An uncertain action may have completed remotely and was not retried; inspect the destination before another apply.",
                ]);
        }

        bool AnyCompleted() => RemoteSyncOutcomes.AnyCompleted(outcomes.Select(x => x.State));

        void AddCurrentOutcome(ActionState state)
        {
            string? calendarId = action == CalendarActionKind.DeleteCalendar ? existing?.Id : created;
            AddOutcome(new CalendarActionOutcome(
                Action: action,
                CalendarId: calendarId,
                EventId: eventId,
                State: state,
                desiredIndex));
        }

        CalendarSyncResult AuthenticationFailure()
        {
            var effects = AnyCompleted();
            AddCurrentOutcome(ActionState.Failed);
            var authRequired = new AuthenticationRequiredException(provider: "google", teacher: profile ?? "");
            return Result(
                CliExit.AfterEffects(CliExit.AuthenticationRequired, effects),
                [authRequired.Message]);
        }

        CalendarSyncResult Result(
            int exit,
            string[] errors,
            bool reportRemaining = true)
        {
            if (apply && exit != CliExit.Success && reportRemaining)
            {
                var finished = outcomes.Select(PlanId)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var step in plan.Where(step => !finished.Contains(step.Id)))
                {
                    var skipped = new CalendarActionOutcome(
                        Action: step.Action,
                        CalendarId: step.CalendarId,
                        EventId: null,
                        State: ActionState.NotAttempted,
                        step.DesiredEventIndex);
                    Report(
                        id: step.Id,
                        status: skipped.State,
                        skipped,
                        new CalendarNotAttemptedMessage(step.Action, step.DesiredEventIndex));
                }
            }
            return new(
                Account: account,
                CalendarName: name,
                existing,
                deleted,
                desired,
                CreatedCalendarId: created,
                outcomes,
                exit,
                Errors: errors,
                Warnings: warnings.ToArray());
        }
    }
}
