using System.Collections.Immutable;
using FmiScheduleUpdates;
using FmiWebsiteInterop;
using ScheduleService.Calendars;
using ScheduleService.Timetables;
using ScheduleService.Webhooks;

namespace ScheduleService.Updates;

/// <summary>Brings the served timetable up to date with the faculty's website.</summary>
public sealed partial class TimetableRefresher(
    FmiScheduleClient website,
    SourceFiles files,
    FacultyClock clock,
    TimeProvider time,
    CurrentTimetable current,
    TimetableStore store,
    WebhookOutbox outbox,
    ILogger<TimetableRefresher> logger)
{
    private ImportedSources? _imported;

    /// <param name="Sources">What the served timetable was made from.</param>
    /// <param name="Unread">What is missing from it.</param>
    private sealed record ImportedSources(TimetableSources Sources, ImmutableArray<string> Unread);

    /// <summary>Serves the timetable of the last run until the website is read.</summary>
    public async Task LoadStoredAsync(CancellationToken cancellationToken)
    {
        StoredTimetable? stored;
        try
        {
            stored = await store.TryLoadAsync(cancellationToken);
        }
        // Another version of the service can have written it. The website has everything in it.
        catch (InvalidDataFileException e)
        {
            LogUnreadable(e);
            return;
        }
        if (stored is null)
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
    /// <returns>What is missing from the timetable because it can't be downloaded or read.</returns>
    public async Task<ImmutableArray<string>> RefreshAsync(CancellationToken cancellationToken)
    {
        var page = await website.ReadPageAsync(cancellationToken);
        var selection = SourceSelection.Select(page, clock.Today);
        var sources = await files.DownloadAllAsync(selection, cancellationToken);
        if (_imported is null || !sources.AreSameAs(_imported.Sources))
        {
            _imported = await ImportAsync(sources, cancellationToken);
        }
        return [.. sources.Problems, .. _imported.Unread];
    }

    private async Task<ImportedSources> ImportAsync(TimetableSources sources, CancellationToken cancellationToken)
    {
        var imported = FmiScheduleImporter.Import(
            new(
                sources.Selection.PeriodStart,
                sources.Lessons,
                Sources: [])
            {
                DatedSources = sources.DatedSources,
                GroupSources = sources.LessonsOfOtherSemester,
            },
            strict: false,
            cancellationToken);
        if (imported.SourceConflicts is { } conflicts)
        {
            LogConflicts(conflicts);
        }
        foreach (var entry in imported.Unread)
        {
            LogUnread(entry);
        }

        var timetable = TimetableProjection.Create(
            imported,
            sources.Selection.Term,
            sources.Selection.Periods);
        await ApplyAsync(
            sources,
            timetable,
            cancellationToken);
        var unread = imported.Unread.Select(entry => $"{entry.Source}, {entry.Place}: {entry.Reason}");
        return new(sources, [.. unread]);
    }

    private async Task ApplyAsync(
        TimetableSources sources,
        Timetable timetable,
        CancellationToken cancellationToken)
    {
        var previous = current.TryGet();
        if (previous is not null)
        {
            timetable = LessonIdentity.Keep(before: previous.Timetable, after: timetable);
        }
        var version = TimetableVersion.Of(timetable);
        var isNewVersion = previous?.Version != version;
        var changedAt = isNewVersion
            ? time.GetUtcNow()
            : previous!.ChangedAt;
        var updated = new StoredTimetable(
            sources.Files,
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

    [LoggerMessage(LogLevel.Warning, "The stored timetable can't be used")]
    private partial void LogUnreadable(Exception e);

    [LoggerMessage(LogLevel.Warning, "Part of a timetable can't be read: {Entry}")]
    private partial void LogUnread(UnreadEntry entry);

    [LoggerMessage(LogLevel.Information, "Serving timetable {Version} with {Lessons} lessons of {Groups} groups")]
    private partial void LogImported(
        string version,
        int lessons,
        int groups);

    [LoggerMessage(LogLevel.Warning, "The published schedule has overlapping lessons. {Conflicts}")]
    private partial void LogConflicts(string conflicts);
}
