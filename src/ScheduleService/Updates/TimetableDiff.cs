using System.Collections.Immutable;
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
/// Finds which lessons changed between two timetables. A lesson that moved to another time, room or
/// teacher is one modification.
/// </summary>
public static class TimetableDiff
{
    public static ImmutableArray<LessonChange> Compare(Timetable before, Timetable after)
    {
        var (removed, added) = RemoveUnchanged(before: before, after: after);
        var changes = new List<LessonChange>();
        Pair(SameStudents);
        Pair(lesson => $"{lesson.Course}|{lesson.Type}");
        Pair(lesson => $"{lesson.Course}|{lesson.Day}|{lesson.Slot}");

        changes.AddRange(removed.Select(lesson => new LessonChange(
            LessonChangeKind.Removed,
            Before: lesson,
            After: null)));
        changes.AddRange(added.Select(lesson => new LessonChange(
            LessonChangeKind.Added,
            Before: null,
            After: lesson)));
        return
        [
            .. changes.OrderBy(change => Place(change).Day.FromMonday())
                .ThenBy(change => Place(change).Slot)
                .ThenBy(change => Place(change).Course, StringComparer.Ordinal)
                .ThenBy(change => change.Kind),
        ];

        static TimetableLesson Place(LessonChange change) => change.After ?? change.Before!;

        // Lessons compete only with those that have the same key, which are few. The pairs with the
        // fewest differences win.
        void Pair(Func<TimetableLesson, string> key)
        {
            var candidates = removed.Join(
                    added,
                    outerKeySelector: key,
                    innerKeySelector: key,
                    CreateCandidate)
                .Where(pair => LessonFields.ShareGroup(before: pair.Before, after: pair.After))
                .OrderBy(pair => pair.Distance)
                .ToArray();
            foreach (var (old, @new, _) in candidates)
            {
                if (!removed.Contains(old) || !added.Contains(@new))
                {
                    continue;
                }
                removed.Remove(old);
                added.Remove(@new);
                changes.Add(new(
                    LessonChangeKind.Modified,
                    Before: old,
                    After: @new));
            }
        }
    }

    private static Candidate CreateCandidate(TimetableLesson before, TimetableLesson after)
    {
        int distance = LessonFields.Distance(before: before, after: after);
        return new(
            Before: before,
            After: after,
            distance);
    }

    /// <param name="Removed">Lessons that are only in the earlier timetable.</param>
    /// <param name="Added">Lessons that are only in the later timetable.</param>
    private readonly record struct Unmatched(HashSet<TimetableLesson> Removed, HashSet<TimetableLesson> Added);

    private readonly record struct Candidate(
        TimetableLesson Before,
        TimetableLesson After,
        int Distance);

    private static Unmatched RemoveUnchanged(Timetable before, Timetable after)
    {
        var removed = new HashSet<TimetableLesson>(ReferenceEqualityComparer.Instance);
        var unmatched = after.Lessons.GroupBy(LessonFields.Describe)
            .ToDictionary(
                keySelector: lessons => lessons.Key,
                elementSelector: lessons => new Queue<TimetableLesson>(lessons));
        foreach (var lesson in before.Lessons)
        {
            if (unmatched.TryGetValue(LessonFields.Describe(lesson), out var same)
                && same.TryDequeue(out _))
            {
                continue;
            }
            removed.Add(lesson);
        }
        var added = unmatched.Values.SelectMany(lessons => lessons)
            .ToHashSet<TimetableLesson>(ReferenceEqualityComparer.Instance);
        return new(Removed: removed, Added: added);
    }

    private static string SameStudents(TimetableLesson lesson)
    {
        return $"{lesson.Course}|{lesson.Type}|{LessonFields.DescribeAttendance(lesson)}";
    }
}

internal static class LessonFields
{
    private sealed record Field(string Name, Func<TimetableLesson, string> Read);

    private static readonly ImmutableArray<Field> Fields =
    [
        new("day", lesson => $"{lesson.Day}"),
        new("slot", lesson => $"{lesson.Slot}"),
        new("start", lesson => $"{lesson.Start:O}"),
        new("end", lesson => $"{lesson.End:O}"),
        new("parity", lesson => $"{lesson.Parity}"),
        new("course", lesson => lesson.Course),
        new("type", lesson => $"{lesson.Type}"),
        new("teachers", lesson => string.Join('|', lesson.Teachers)),
        new("room", lesson => lesson.Room ?? ""),
        new("attendance", DescribeAttendance),
    ];

    public static IEnumerable<string> Differences(TimetableLesson before, TimetableLesson after)
    {
        return Fields.Where(field => field.Read(before) != field.Read(after))
            .Select(field => field.Name);
    }

    public static int Distance(TimetableLesson before, TimetableLesson after)
    {
        return Differences(before: before, after: after)
            .Count();
    }

    public static string Describe(TimetableLesson lesson)
    {
        var values = Fields.Select(field => field.Read(lesson));
        return string.Join('\n', values);
    }

    public static string DescribeAttendance(TimetableLesson lesson)
    {
        var attendance = lesson.Attendance.Select(DescribeAttendance);
        return string.Join(';', attendance);
    }

    private static string DescribeAttendance(LessonAttendance attendance)
    {
        var options = attendance.Options.Select(option => $"{option.Choice}={option.Option}");
        return $"{attendance.Group}:{string.Join('|', options)}";
    }

    public static bool ShareGroup(TimetableLesson before, TimetableLesson after)
    {
        var groups = before.Attendance.Select(attendance => attendance.Group)
            .ToHashSet();
        return after.Attendance.Any(attendance => groups.Contains(attendance.Group));
    }
}
