using System.Collections.Immutable;
using ScheduleLib.Dates;
using ScheduleService.Calendars;
using ScheduleService.Timetables;

namespace ScheduleService.Api;

/// <summary>The weekly timetable.</summary>
public sealed record WeekAnswer
{
    public required string Version { get; init; }
    public required ImmutableArray<TimetableLesson> Lessons { get; init; }
}

/// <summary>The lessons of one date.</summary>
public sealed record DayAnswer
{
    public required string Version { get; init; }
    public required DateOnly Date { get; init; }
    public required DayOfWeek Day { get; init; }

    /// <summary>Why there can't be lessons, if there can't.</summary>
    public required DayStatus Status { get; init; }

    public required Parity? WeekParity { get; init; }
    public required ImmutableArray<TimetableLesson> Lessons { get; init; }

    /// <summary>
    /// Groups that the service has no semester dates for. Their lessons are missing here and appear
    /// only in the weekly timetable.
    /// </summary>
    public required ImmutableArray<string> GroupsWithoutTeachingDates { get; init; }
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
    public required ImmutableArray<SemesterDateRange> TeachingDates { get; init; }
    public required int GroupCount { get; init; }
    public required int TeacherCount { get; init; }
    public required int LessonCount { get; init; }
    public required ImmutableArray<string> GroupsWithoutTeachingDates { get; init; }
}
