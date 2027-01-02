using Microsoft.AspNetCore.Mvc;
using ScheduleService.Timetables;

namespace ScheduleService.Api;

/// <summary>Whose lessons a request is about.</summary>
public readonly record struct LessonRequest
{
    /// <summary>A group, such as IA2501. Case and punctuation don't matter.</summary>
    [FromQuery(Name = "group")]
    public string? Group { get; init; }

    /// <summary>
    /// What a student of the group has: an optional subject, a subgroup, a language. Can be repeated.
    /// The choices of each group and their options are at /api/v1/groups.
    /// </summary>
    [FromQuery(Name = "option")]
    public string[]? Options { get; init; }

    /// <summary>The full name of a teacher, or the last name when nobody else has it.</summary>
    [FromQuery(Name = "teacher")]
    public string? Teacher { get; init; }

    public LessonSelection Select(TimetableIndex index)
    {
        var group = SelectGroup(index);
        var teacher = SelectTeacher(index);
        return new(
            index,
            group,
            teacher);
    }

    private IndexedTeacher? SelectTeacher(TimetableIndex index)
    {
        if (string.IsNullOrEmpty(Teacher))
        {
            return null;
        }
        return index.Teacher(Teacher);
    }

    private GroupSelection? SelectGroup(TimetableIndex index)
    {
        var options = Options ?? [];
        if (!string.IsNullOrEmpty(Group))
        {
            return index.Group(Group)
                .Select(options);
        }
        if (options.Length > 0)
        {
            throw new InvalidParameterException(parameter: "option", problem: "needs a group");
        }
        return null;
    }
}

public sealed class InvalidParameterException(string parameter, string problem)
    : RequestException($"The parameter '{parameter}' {problem}.", StatusCodes.Status400BadRequest)
{
    public string Parameter { get; } = parameter;
    public string Problem { get; } = problem;
}
