using System.Collections.Immutable;
using ScheduleLib.Dates;
using ScheduleService.Timetables;

namespace ScheduleService.Updates;

public enum LessonChangeKind
{
    Added,
    Removed,
    Modified,
}

/// <param name="Kind">What happened to the lesson.</param>
/// <param name="Before">Null for an added lesson.</param>
/// <param name="After">Null for a removed lesson.</param>
public sealed record LessonChange(
    LessonChangeKind Kind,
    TimetableLesson? Before,
    TimetableLesson? After)
{
    /// <summary>The properties that a modification changed.</summary>
    public ImmutableArray<string> ChangedFields
    {
        get
        {
            if (Before is null || After is null)
            {
                return [];
            }
            return [.. LessonFields.Differences(before: Before, after: After)];
        }
    }
}

/// <summary>
/// The weekly lessons of a group take place on other dates, though the lessons themselves are the same.
/// </summary>
/// <param name="Group">Whose semester begins or ends on another day.</param>
/// <param name="Teachers">Who teaches the group every week.</param>
/// <param name="Before">Empty when the dates weren't known.</param>
/// <param name="After">Empty when the dates aren't known any more.</param>
public sealed record TeachingPeriodChange(
    string Group,
    ImmutableArray<string> Teachers,
    ImmutableArray<SemesterDateRange> Before,
    ImmutableArray<SemesterDateRange> After);

/// <summary>
/// Finds what changed between two timetables whose common lessons have the same ids. A
/// lesson that moved to another time, room or teacher is one modification.
/// </summary>
public static class TimetableDiff
{
    public static ImmutableArray<LessonChange> Compare(Timetable before, Timetable after)
    {
        var earlier = ById(before);
        var later = ById(after);
        var removed = before.Lessons.Where(lesson => !later.ContainsKey(lesson.Id))
            .Select(lesson => new LessonChange(
                LessonChangeKind.Removed,
                Before: lesson,
                After: null));
        var others = after.Lessons.Select(lesson => FindChange(before: earlier.GetValueOrDefault(lesson.Id), after: lesson))
            .OfType<LessonChange>();
        return
        [
            .. removed.Concat(others)
                .OrderBy(change => Place(change).Date)
                .ThenBy(change => Place(change).Day.FromMonday())
                .ThenBy(change => Place(change).Start)
                .ThenBy(change => Place(change).Course, StringComparer.Ordinal)
                .ThenBy(change => change.Kind),
        ];

        static Dictionary<string, TimetableLesson> ById(Timetable timetable)
        {
            return timetable.Lessons.ToDictionary(
                keySelector: lesson => lesson.Id,
                elementSelector: lesson => lesson);
        }

        static TimetableLesson Place(LessonChange change) => change.After ?? change.Before!;
    }

    /// <summary>A group that is only in one of the timetables has its lessons added or removed.</summary>
    public static ImmutableArray<TeachingPeriodChange> CompareTeachingPeriods(Timetable before, Timetable after)
    {
        bool IsWeeklyLessonOf(TimetableLesson lesson, string group)
        {
            if (lesson.Date is not null)
            {
                return false;
            }
            bool isAttended = lesson.Attendance.Any(attendance => attendance.Group == group);
            return isAttended;
        }

        ImmutableArray<string> TeachersOf(string group)
        {
            var teachers = after.Lessons.Where(lesson => IsWeeklyLessonOf(lesson, group))
                .SelectMany(lesson => lesson.Teachers)
                .Distinct()
                .Order(StringComparer.Ordinal);
            return [.. teachers];
        }

        TeachingPeriodChange? FindChange(TimetableGroup earlier)
        {
            var later = after.Groups.FirstOrDefault(group => group.Name == earlier.Name);
            if (later is null)
            {
                return null;
            }
            if (later.TeachingPeriods.SequenceEqual(earlier.TeachingPeriods))
            {
                return null;
            }
            return new(
                later.Name,
                TeachersOf(later.Name),
                Before: earlier.TeachingPeriods,
                After: later.TeachingPeriods);
        }

        return [.. before.Groups.Select(FindChange).OfType<TeachingPeriodChange>()];
    }

    private static LessonChange? FindChange(TimetableLesson? before, TimetableLesson after)
    {
        if (before is null)
        {
            return new(
                LessonChangeKind.Added,
                Before: null,
                After: after);
        }
        if (LessonFields.Describe(before) == LessonFields.Describe(after))
        {
            return null;
        }
        return new(
            LessonChangeKind.Modified,
            Before: before,
            After: after);
    }
}
