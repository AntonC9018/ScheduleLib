using System.Collections.Immutable;
using ScheduleLib;
using ScheduleLib.Dates;

namespace ScheduleService.Timetables;

/// <summary>
/// The lessons of one semester with names in place of ids. This is what the service stores,
/// compares and answers with.
/// </summary>
public sealed record Timetable
{
    public required Term Term { get; init; }
    public required ImmutableArray<TimetableGroup> Groups { get; init; }
    public required ImmutableArray<string> Teachers { get; init; }

    /// <summary>In the order of the week.</summary>
    public required ImmutableArray<TimetableLesson> Lessons { get; init; }
}

public sealed record TimetableGroup
{
    public required string Name { get; init; }
    public required int Grade { get; init; }
    public required Language Language { get; init; }
    public required AttendanceMode AttendanceMode { get; init; }

    /// <summary>Null when the academic calendar has no dates for the group.</summary>
    public required SemesterDateRange? TeachingDates { get; init; }

    public required ImmutableArray<StudentChoice> Choices { get; init; }
}

/// <summary>
/// Something that students of a group decide on or are assigned to, such as an optional subject or a
/// subgroup. A student has one of the options.
/// </summary>
public sealed record StudentChoice(string Name, ImmutableArray<string> Options);

/// <summary>
/// Everything that happens in one place at one time. Parts of it that the schedule tells apart only
/// by who attends are one lesson.
/// </summary>
public sealed record TimetableLesson
{
    public required DayOfWeek Day { get; init; }

    /// <summary>Counted from 1, as on the faculty's timetable.</summary>
    public required int Slot { get; init; }

    public required TimeOnly Start { get; init; }
    public required TimeOnly End { get; init; }
    public required Parity Parity { get; init; }
    public required string Course { get; init; }
    public required LessonType Type { get; init; }
    public required ImmutableArray<string> Teachers { get; init; }
    public required string? Room { get; init; }
    public required ImmutableArray<LessonAttendance> Attendance { get; init; }
}

/// <summary>The students of a group who have all of the options. Without options, all of them.</summary>
public sealed record LessonAttendance(string Group, ImmutableArray<SelectedOption> Options);

public sealed record SelectedOption(string Choice, string Option);
