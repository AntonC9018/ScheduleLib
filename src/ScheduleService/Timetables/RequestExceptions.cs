using System.Collections.Immutable;

namespace ScheduleService.Timetables;

public sealed class UnknownGroupException(string group)
    : RequestException($"There is no group '{group}' in the timetable.", StatusCodes.Status404NotFound)
{
    public string Group { get; } = group;
}

public sealed class UnknownTeacherException(string teacher)
    : RequestException($"There is no teacher '{teacher}' in the timetable.", StatusCodes.Status404NotFound)
{
    public string Teacher { get; } = teacher;
}

public sealed class AmbiguousGroupException : RequestException
{
    public AmbiguousGroupException(string group, IEnumerable<string> candidates)
        : this(group, [.. candidates])
    {
    }

    private AmbiguousGroupException(string group, ImmutableArray<string> candidates)
        : base(
            $"Several groups match '{group}': {string.Join(", ", candidates)}.",
            StatusCodes.Status400BadRequest)
    {
        Group = group;
        Candidates = candidates;
    }

    public string Group { get; }
    public ImmutableArray<string> Candidates { get; }
}

public sealed class AmbiguousTeacherException : RequestException
{
    public AmbiguousTeacherException(string teacher, IEnumerable<string> candidates)
        : this(teacher, [.. candidates])
    {
    }

    private AmbiguousTeacherException(string teacher, ImmutableArray<string> candidates)
        : base(
            $"Several teachers match '{teacher}': {string.Join(", ", candidates)}.",
            StatusCodes.Status400BadRequest)
    {
        Teacher = teacher;
        Candidates = candidates;
    }

    public string Teacher { get; }
    public ImmutableArray<string> Candidates { get; }
}

public sealed class UnknownOptionException(string option, TimetableGroup group)
    : RequestException(
        $"'{option}' isn't an option of {group.Name}. Its options are: {Describe(group)}.",
        StatusCodes.Status400BadRequest)
{
    public string Option { get; } = option;
    public TimetableGroup Group { get; } = group;

    private static string Describe(TimetableGroup group)
    {
        var options = group.Choices.SelectMany(choice => choice.Options);
        return string.Join(", ", options);
    }
}

public sealed class TeachingDatesUnknownException(string group)
    : RequestException(
        $"The academic calendar of {group} isn't configured, so its lessons have no dates.",
        StatusCodes.Status503ServiceUnavailable)
{
    public string Group { get; } = group;
}
