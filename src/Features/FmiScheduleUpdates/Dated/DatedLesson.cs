using System.Collections.Immutable;
using ScheduleLib;

namespace FmiScheduleUpdates;

/// <summary>A lesson or an exam that takes place once. The ids are those of the imported schedule.</summary>
public sealed record DatedLesson
{
    public required DateOnly Date { get; init; }

    /// <summary>As numbered by the timetable, counted from 1. Null when it has no number for the time.</summary>
    public required int? Slot { get; init; }

    public required TimeOnly Start { get; init; }

    /// <summary>Null when the timetable doesn't say it.</summary>
    public required TimeOnly? End { get; init; }

    public required LessonType Type { get; init; }
    public required CourseId Course { get; init; }
    public required ImmutableArray<TeacherId> Teachers { get; init; }
    public required ImmutableArray<RoomId> Rooms { get; init; }
    public required ImmutableArray<DatedAttendance> Attendance { get; init; }
}

/// <summary>The students of a group who are in both of its parts.</summary>
/// <param name="Group">The group that attends.</param>
/// <param name="SubGroup">The part of the group, or all of it.</param>
/// <param name="Language">
/// The part of the group that has the exams in this language, or all of it. Students of an English group
/// can have them with other groups.
/// </param>
public readonly record struct DatedAttendance(
    GroupId Group,
    SubGroup SubGroup,
    SubGroup Language);

/// <summary>Part of a timetable that the schedule is missing, because its text isn't understood.</summary>
/// <param name="Source">The timetable.</param>
/// <param name="Place">Where in it.</param>
/// <param name="Text">What it says there.</param>
/// <param name="Reason">What is wrong with it.</param>
public sealed record UnreadEntry(
    string Source,
    string Place,
    string Text,
    string Reason);

public enum DatedSourceKind
{
    /// <summary>A workbook with the lessons and exams of part-time groups.</summary>
    PartTimeLessons,

    /// <summary>A PDF with the exams of day groups.</summary>
    Exams,
}

public sealed record DatedSource(
    string Name,
    DatedSourceKind Kind,
    byte[] Content);
