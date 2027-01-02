using System.Collections.Immutable;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Webhooks;

/// <param name="PreviousVersion">The version that was served before.</param>
/// <param name="PreviousChangedAt">When that version appeared.</param>
/// <param name="Version">The new version.</param>
/// <param name="ChangedAt">When the service saw the change.</param>
/// <param name="Term">The semester of the new version.</param>
/// <param name="Changes">Null when the new version is of another semester.</param>
public sealed record TimetableChange(
    string PreviousVersion,
    DateTimeOffset PreviousChangedAt,
    string Version,
    DateTimeOffset ChangedAt,
    Term Term,
    ImmutableArray<LessonChange>? Changes)
{
    /// <summary>
    /// The same when the service finds the change again after it was interrupted, and different when
    /// the website goes back and forth between two versions.
    /// </summary>
    public string Identity => $"{PreviousVersion}:{PreviousChangedAt:O}:{Version}";

    public static TimetableChange Between(PublishedTimetable before, StoredTimetable after)
    {
        ImmutableArray<LessonChange>? changes = null;
        if (before.Timetable.Term == after.Timetable.Term)
        {
            changes = TimetableDiff.Compare(before: before.Timetable, after: after.Timetable);
        }
        return new(
            PreviousVersion: before.Version,
            PreviousChangedAt: before.ChangedAt,
            Version: after.Version,
            ChangedAt: after.ChangedAt,
            after.Timetable.Term,
            changes);
    }
}
