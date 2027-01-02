using System.Collections.Immutable;

namespace ScheduleService.Timetables;

/// <summary>What a lesson says. Its id isn't a part of that.</summary>
internal static class LessonFields
{
    private sealed record Field(string Name, Func<TimetableLesson, string> Read);

    private const string Attendance = "attendance";

    private static readonly ImmutableArray<Field> Fields =
    [
        new("date", lesson => $"{lesson.Date:O}"),
        new("day", lesson => $"{lesson.Day}"),
        new("slot", lesson => $"{lesson.Slot}"),
        new("start", lesson => $"{lesson.Start:O}"),
        new("end", lesson => $"{lesson.End:O}"),
        new("parity", lesson => $"{lesson.Parity}"),
        new("course", lesson => lesson.Course),
        new("type", lesson => $"{lesson.Type}"),
        new("teachers", lesson => string.Join('|', lesson.Teachers)),
        new("room", lesson => lesson.Room ?? ""),
        new(Attendance, DescribeAttendance),
    ];

    public static IEnumerable<string> Differences(TimetableLesson before, TimetableLesson after)
    {
        return Fields.Where(field => field.Read(before) != field.Read(after))
            .Select(field => field.Name);
    }

    public static string Describe(TimetableLesson lesson)
    {
        var values = Fields.Select(field => field.Read(lesson));
        return string.Join('\n', values);
    }

    /// <summary>The same for the parts of one lesson.</summary>
    public static string DescribePlace(TimetableLesson lesson)
    {
        var values = Fields.Where(field => field.Name != Attendance)
            .Select(field => field.Read(lesson));
        return string.Join('\n', values);
    }

    public static string DescribeAttendance(TimetableLesson lesson)
    {
        var attendance = lesson.Attendance.Select(DescribeAttendance);
        return string.Join(';', attendance);
    }

    public static string DescribeAttendance(LessonAttendance attendance)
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
