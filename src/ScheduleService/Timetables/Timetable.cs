using System.Collections.Immutable;
using System.Text.Json.Serialization;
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

    /// <summary>
    /// The weekly lessons in the order of the week, followed by the ones with dates and the exams in
    /// the order of their dates.
    /// </summary>
    public required ImmutableArray<TimetableLesson> Lessons { get; init; }
}

public sealed record TimetableGroup
{
    public required string Name { get; init; }
    public required int Grade { get; init; }
    public required Language Language { get; init; }
    public required AttendanceMode AttendanceMode { get; init; }

    /// <summary>Empty when neither the website nor the academic calendar has dates for the group.</summary>
    public required ImmutableArray<SemesterDateRange> TeachingPeriods { get; init; }

    /// <summary>Empty when the website has no exam dates for the group.</summary>
    public required ImmutableArray<SemesterDateRange> ExamPeriods { get; init; }

    public required ImmutableArray<GroupChoice> Choices { get; init; }
}

/// <summary>
/// Something that students of a group decide on or are assigned to, such as an optional subject or a
/// subgroup. A student has at most one of the options.
/// </summary>
public sealed record GroupChoice(string Name, ImmutableArray<string> Options);

/// <summary>
/// Everything that happens in one place at one time. Parts of it that the schedule tells apart only
/// by who attends are one lesson. Exams are lessons too.
/// </summary>
public sealed record TimetableLesson
{
    private static readonly TimeSpan UsualExamDuration = TimeSpan.FromHours(3);
    private static readonly TimeOnly LastMinute = new(hour: 23, minute: 59);

    /// <summary>Stays the same when a new version of the timetable changes the lesson.</summary>
    public required string Id { get; init; }

    /// <summary>Null when the lesson repeats every week.</summary>
    public required DateOnly? Date { get; init; }

    public required DayOfWeek Day { get; init; }

    /// <summary>
    /// Counted from 1, as on the timetable that the lesson comes from. Null when that one has no
    /// number for the time.
    /// </summary>
    public required int? Slot { get; init; }

    public required TimeOnly Start { get; init; }

    /// <summary>Null when the timetable doesn't say it, as for exams.</summary>
    public required TimeOnly? End { get; init; }

    /// <summary>Null when the lesson has a date.</summary>
    public required Parity? Parity { get; init; }

    public required string Course { get; init; }
    public required LessonType Type { get; init; }
    public required ImmutableArray<string> Teachers { get; init; }
    public required string? Room { get; init; }
    public required ImmutableArray<LessonAttendance> Attendance { get; init; }

    /// <summary>For when something has to be assumed about an end that the timetable doesn't say.</summary>
    [JsonIgnore]
    public TimeOnly LikelyEnd
    {
        get
        {
            if (End is { } end)
            {
                return end;
            }
            var likely = Start.Add(UsualExamDuration, out int daysLater);
            if (daysLater > 0)
            {
                return LastMinute;
            }
            return likely;
        }
    }

    [JsonIgnore]
    public bool IsExam => Type == LessonType.Exam;
}

/// <summary>The students of a group who have all of the options. Without options, all of them.</summary>
public sealed record LessonAttendance(string Group, ImmutableArray<SelectedOption> Options)
{
    /// <summary>Puts the parts of one lesson together.</summary>
    public static ImmutableArray<LessonAttendance> Merge(IEnumerable<LessonAttendance> parts)
    {
        var attendance = parts.DistinctBy(LessonFields.DescribeAttendance)
            .OrderBy(LessonFields.DescribeAttendance, StringComparer.Ordinal)
            .ToImmutableArray();
        if (attendance.IsEmpty)
        {
            throw new LessonWithoutGroupsException();
        }
        return attendance;
    }
}

public sealed record SelectedOption(string Choice, string Option);
