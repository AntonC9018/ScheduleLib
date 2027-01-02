using ScheduleService.Timetables;

namespace ScheduleService.Updates;

/// <summary>A timetable that is being served.</summary>
public sealed record PublishedTimetable
{
    public required string Version { get; init; }
    public required TimetableIndex Index { get; init; }

    /// <summary>When the service first saw this version.</summary>
    public required DateTimeOffset ChangedAt { get; init; }

    public Timetable Timetable => Index.Timetable;
}

/// <summary>Keeps the timetable in memory. Requests see either the old or the new one.</summary>
public sealed class CurrentTimetable
{
    private volatile PublishedTimetable? _published;

    public PublishedTimetable? TryGet() => _published;

    public PublishedTimetable Get() => _published ?? throw new TimetableNotReadyException();

    public void Publish(PublishedTimetable timetable)
    {
        _published = timetable;
    }
}

public sealed class TimetableNotReadyException()
    : RequestException(
        "The timetable hasn't been imported yet. Try again in a few minutes.",
        StatusCodes.Status503ServiceUnavailable);
