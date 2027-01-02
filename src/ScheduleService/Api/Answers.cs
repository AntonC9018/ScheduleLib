using System.Collections.Immutable;
using ScheduleLib.Dates;
using ScheduleService.Calendars;
using ScheduleService.Timetables;

namespace ScheduleService.Api;

/// <summary>The lessons of the semester, or its exams.</summary>
public sealed record LessonsAnswer
{
    public required string Version { get; init; }
    public required ImmutableArray<TimetableLesson> Lessons { get; init; }
}

/// <summary>The lessons and exams of one date.</summary>
public sealed record DayAnswer
{
    public required string Version { get; init; }
    public required DateOnly Date { get; init; }
    public required DayOfWeek Day { get; init; }

    /// <summary>What kind of day it is, for when there are no lessons.</summary>
    public required DayStatus Status { get; init; }

    public required Parity? WeekParity { get; init; }
    public required ImmutableArray<TimetableLesson> Lessons { get; init; }

    /// <summary>
    /// Groups that the service has no semester dates for. Their lessons are missing here and appear
    /// only in the weekly timetable.
    /// </summary>
    public required ImmutableArray<string> GroupsWithoutTeachingDates { get; init; }
}

/// <summary>All dates that have lessons or exams.</summary>
public sealed record DatesAnswer
{
    public required string Version { get; init; }

    /// <summary>Each lesson once, though most take place on many dates.</summary>
    public required ImmutableArray<TimetableLesson> Lessons { get; init; }

    /// <summary>In order.</summary>
    public required ImmutableArray<DateWithLessons> Dates { get; init; }

    /// <summary>
    /// Groups that the service has no semester dates for. Their lessons are missing here and appear
    /// only in the weekly timetable.
    /// </summary>
    public required ImmutableArray<string> GroupsWithoutTeachingDates { get; init; }
}

public sealed record DateWithLessons
{
    public required DateOnly Date { get; init; }
    public required DayOfWeek Day { get; init; }
    public required Parity? WeekParity { get; init; }

    /// <summary>In the order of the day.</summary>
    public required ImmutableArray<string> LessonIds { get; init; }
}

public sealed record StatusAnswer
{
    /// <summary>Changes together with the content of the timetable.</summary>
    public required string Version { get; init; }

    public required DateTimeOffset ChangedAt { get; init; }
    public required DateTimeOffset? LastCheckedAt { get; init; }

    /// <summary>The last time that the website could be read. Older than the check after a failure.</summary>
    public required DateTimeOffset? LastSucceededAt { get; init; }

    public required Term Term { get; init; }
    public required ImmutableArray<SemesterDateRange> TeachingPeriods { get; init; }
    public required ImmutableArray<SemesterDateRange> ExamPeriods { get; init; }
    public required int GroupCount { get; init; }
    public required int TeacherCount { get; init; }
    public required int LessonCount { get; init; }
    public required ImmutableArray<string> GroupsWithoutTeachingDates { get; init; }

    /// <summary>What the last check couldn't get or read on the website.</summary>
    public required ImmutableArray<string> Problems { get; init; }
}
