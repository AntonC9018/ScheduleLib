using FmiScheduleUpdates;
using FmiWebsiteInterop;
using ScheduleService.Calendars;
using ScheduleService.Timetables;
using ScheduleService.Webhooks;

namespace ScheduleService.Updates;

/// <summary>Brings the served timetable up to date with the faculty's website.</summary>
public sealed partial class TimetableRefresher(
    FmiScheduleClient website,
    FacultyClock clock,
    TimeProvider time,
    CurrentTimetable current,
    TimetableStore store,
    WebhookOutbox outbox,
    ILogger<TimetableRefresher> logger)
{
    private SourceSelection? _imported;

    /// <summary>Serves the timetable of the last run until the website is read.</summary>
    public async Task LoadStoredAsync(CancellationToken cancellationToken)
    {
        if (await store.TryLoadAsync(cancellationToken) is not { } stored)
        {
            return;
        }
        Publish(stored);
        LogLoaded(stored.Version, stored.ChangedAt);
    }

    /// <summary>
    /// The first import of a run always happens, because a new version of the service can read the same
    /// files differently.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var downloads = await website.DownloadAsync(cancellationToken);
        var selection = SourceSelection.Select(downloads, clock.Today);
        if (selection.HasSameSourcesAs(_imported))
        {
            return;
        }

        var timetable = Import(selection, cancellationToken);
        await ApplyAsync(
            selection,
            timetable,
            cancellationToken);
        _imported = selection;
    }

    private Timetable Import(SourceSelection selection, CancellationToken cancellationToken)
    {
        var imported = FmiScheduleImporter.Import(
            new(
                selection.PeriodStart,
                selection.Downloads,
                selection.Sources),
            strict: false,
            cancellationToken);
        if (imported.SourceConflicts is { } conflicts)
        {
            LogConflicts(conflicts);
        }
        return TimetableProjection.Create(imported, selection.Term);
    }

    private async Task ApplyAsync(
        SourceSelection selection,
        Timetable timetable,
        CancellationToken cancellationToken)
    {
        var previous = current.TryGet();
        var version = TimetableVersion.Of(timetable);
        var isNewVersion = previous?.Version != version;
        var changedAt = isNewVersion
            ? time.GetUtcNow()
            : previous!.ChangedAt;
        var updated = new StoredTimetable(
            selection.Sources,
            version,
            changedAt,
            timetable);

        // The outbox comes first: if the service stops in between, the next start finds the same
        // change again and the outbox recognizes it.
        if (isNewVersion && previous is not null)
        {
            await outbox.AddAsync(
                TimetableChange.Between(previous, updated),
                cancellationToken);
        }
        await store.SaveAsync(updated, cancellationToken);
        Publish(updated);
        LogImported(
            version,
            lessons: timetable.Lessons.Length,
            groups: timetable.Groups.Length);
    }

    private void Publish(StoredTimetable stored)
    {
        current.Publish(new()
        {
            Version = stored.Version,
            Index = new(stored.Timetable),
            ChangedAt = stored.ChangedAt,
        });
    }

    [LoggerMessage(LogLevel.Information, "Serving the stored timetable {Version} from {ChangedAt}")]
    private partial void LogLoaded(string version, DateTimeOffset changedAt);

    [LoggerMessage(LogLevel.Information, "Serving timetable {Version} with {Lessons} lessons of {Groups} groups")]
    private partial void LogImported(
        string version,
        int lessons,
        int groups);

    [LoggerMessage(LogLevel.Warning, "The published schedule has overlapping lessons. {Conflicts}")]
    private partial void LogConflicts(string conflicts);
}
