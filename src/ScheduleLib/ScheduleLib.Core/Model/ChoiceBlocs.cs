using System.Collections.Immutable;
using System.Diagnostics;

namespace ScheduleLib;

/// <summary>
/// One option of a <see cref="ChoiceBloc"/>: the value students select and the courses it stands
/// for. Courses of the same option are alternative names of one discipline in the schedule source.
/// </summary>
public readonly record struct CurriculumOption(Alternative Value, ImmutableArray<CourseId> Courses);

/// <summary>
/// A curriculum package of a group: every student takes exactly one of its options, independently
/// of the group's other blocs. An optional package also has a <see cref="Declined"/> value, which
/// stands for taking none of the options and is carried by no lesson.
/// </summary>
public sealed class ChoiceBloc
{
    public ChoiceBloc(
        string name,
        ImmutableArray<CurriculumOption> options,
        Alternative declined)
    {
        Name = name;
        Options = options;
        Declined = declined;
    }

    public string Name { get; }
    public ImmutableArray<CurriculumOption> Options { get; }

    /// <summary><see cref="Alternative.All"/> when students cannot decline the package.</summary>
    public Alternative Declined { get; }

    public bool IsOptional => Declined != Alternative.All;

    /// <summary>
    /// The bloc of lesson alternatives that no declared bloc of the group covers. They exclude each
    /// other, because nothing in the configuration says that they are independent.
    /// </summary>
    public static ChoiceBloc Undeclared { get; } = new(
        name: "Alternative",
        options: [],
        declined: Alternative.All);
}

/// <summary>The option a lesson belongs to, as seen by one of its groups.</summary>
public readonly record struct LessonChoice(ChoiceBloc Bloc, Alternative Option)
{
    public bool IsDeclared => Bloc != ChoiceBloc.Undeclared;
}

public static class ChoiceBlocHelper
{
    /// <summary>
    /// A lesson alternative that names an option wins over the course, so teaching sections of one
    /// course can be options of their own.
    /// </summary>
    public static LessonChoice? FindChoice(
        this ImmutableArray<ChoiceBloc> blocs,
        CourseId course,
        Alternative alternative)
    {
        if (alternative != Alternative.All)
        {
            if (FindOption(option => option.Value == alternative) is { } named)
            {
                return named;
            }
        }
        if (FindOption(option => option.Courses.Contains(course)) is { } byCourse)
        {
            return byCourse;
        }
        if (alternative != Alternative.All)
        {
            return new(ChoiceBloc.Undeclared, alternative);
        }
        return null;

        LessonChoice? FindOption(Func<CurriculumOption, bool> matches)
        {
            foreach (var bloc in blocs)
            {
                foreach (var option in bloc.Options)
                {
                    if (matches(option))
                    {
                        return new(bloc, option.Value);
                    }
                }
            }
            return null;
        }
    }

    public static LessonChoice? FindChoice(this Group group, in LessonData lesson)
    {
        return group.ChoiceBlocs.FindChoice(lesson.Course, lesson.Alternative);
    }

    /// <summary>
    /// A declared option already tells which students attend, so the specialization of its lessons
    /// says nothing more about the group. It stays on the lesson as the label that the online
    /// registry uses.
    /// </summary>
    public static Specialization GivenChoice(this Specialization specialization, LessonChoice? choice)
    {
        if (choice is { IsDeclared: true })
        {
            return Specialization.All;
        }
        return specialization;
    }
}

/// <summary>A bloc whose choice changes which lessons a student of the group attends.</summary>
/// <param name="Options">
/// The observed options in name order, followed by <see cref="ChoiceBloc.Declined"/> when the bloc
/// is optional.
/// </param>
public readonly record struct OpenChoice(ChoiceBloc Bloc, ImmutableArray<Alternative> Options)
{
    public string Name => Bloc.Name;

    /// <summary>
    /// Includes declared options that no lesson of the group has, because a student of such an
    /// option attends none of the bloc's other lessons.
    /// </summary>
    public IEnumerable<Alternative> SelectableValues
    {
        get
        {
            return Bloc.Options
                .Select(option => option.Value)
                .Union(Options);
        }
    }
}

/// <summary>
/// The choices that are open to the students of each group. A bloc is open when at least two of its
/// options can be selected, counting only the options observed on the group's lessons. Lessons of a
/// bloc that isn't open are shared by the whole group.
/// </summary>
public sealed class OpenChoices
{
    private readonly Schedule _schedule;
    private readonly Dictionary<GroupId, ImmutableArray<OpenChoice>> _byGroup;

    private OpenChoices(Schedule schedule, Dictionary<GroupId, ImmutableArray<OpenChoice>> byGroup)
    {
        _schedule = schedule;
        _byGroup = byGroup;
    }

    public static OpenChoices Build(Schedule schedule)
    {
        var observed = new Dictionary<GroupId, HashSet<LessonChoice>>();
        foreach (var accessor in schedule.EnumerateAllLessons())
        {
            ref readonly var lesson = ref accessor.Lesson;
            foreach (var groupId in lesson.Groups)
            {
                if (schedule.Get(groupId)
                    .FindChoice(lesson) is not { } choice)
                {
                    continue;
                }
                if (!observed.TryGetValue(groupId, out var choices))
                {
                    choices = [];
                    observed.Add(groupId, choices);
                }
                choices.Add(choice);
            }
        }
        var byGroup = observed.ToDictionary(
            keySelector: pair => pair.Key,
            elementSelector: pair => FindOpen(schedule.Get(pair.Key), pair.Value));
        return new(schedule, byGroup);
    }

    public ImmutableArray<OpenChoice> Of(GroupId group)
    {
        return _byGroup.GetValueOrDefault(key: group, defaultValue: []);
    }

    /// <summary>A bloc that <paramref name="selected"/> says nothing about isn't restricted.</summary>
    public bool Includes(
        GroupId groupId,
        in LessonData lesson,
        ImmutableArray<Alternative> selected)
    {
        if (_schedule.Get(groupId)
            .FindChoice(lesson) is not { } choice)
        {
            return true;
        }
        foreach (var open in Of(groupId))
        {
            if (open.Bloc != choice.Bloc)
            {
                continue;
            }
            if (!open.SelectableValues.Any(selected.Contains))
            {
                return true;
            }
            if (selected.Contains(choice.Option))
            {
                return true;
            }
            return false;
        }
        return true;
    }

    /// <summary>A lesson of an option that only some of the group's students take.</summary>
    public bool IsOptional(GroupId groupId, in LessonData lesson)
    {
        if (_schedule.Get(groupId)
            .FindChoice(lesson) is not { } choice)
        {
            return false;
        }
        if (Of(groupId)
            .Any(open => open.Bloc == choice.Bloc))
        {
            return true;
        }
        return false;
    }

    public Specialization SpecializationOf(GroupId groupId, in LessonData lesson)
    {
        var choice = _schedule.Get(groupId)
            .FindChoice(lesson);
        return lesson.Specialization.GivenChoice(choice);
    }

    private static ImmutableArray<OpenChoice> FindOpen(Group group, HashSet<LessonChoice> observed)
    {
        Debug.Assert(
            !group.ChoiceBlocs
                .Where(bloc => bloc.IsOptional)
                .Any(IsDeclinedByALesson),
            "No lesson carries the declined value.");
        return
        [
            .. group.ChoiceBlocs
                .Append(ChoiceBloc.Undeclared)
                .Select(bloc => new OpenChoice(bloc, SelectableOptions(bloc)))
                .Where(open => open.Options.Length >= 2),
        ];

        bool IsDeclinedByALesson(ChoiceBloc bloc)
        {
            if (observed.Any(choice => choice.Option == bloc.Declined))
            {
                return true;
            }
            return false;
        }

        ImmutableArray<Alternative> SelectableOptions(ChoiceBloc bloc)
        {
            var options = observed.Where(choice => choice.Bloc == bloc)
                .Select(choice => choice.Option)
                .OrderBy(option => option.Value, StringComparer.Ordinal)
                .ToImmutableArray();
            if (!bloc.IsOptional || options.IsEmpty)
            {
                return options;
            }
            return options.Add(bloc.Declined);
        }
    }
}

/// <summary>One selected option for each open bloc of a group, in bloc order.</summary>
public readonly struct ChoiceVector : IEquatable<ChoiceVector>
{
    private readonly ImmutableArray<Alternative> _options;

    private ChoiceVector(ImmutableArray<Alternative> options)
    {
        _options = options;
    }

    public ImmutableArray<Alternative> Options
    {
        get
        {
            if (_options.IsDefault)
            {
                return [];
            }
            return _options;
        }
    }

    public ChoiceVector Add(Alternative option) => new(Options.Add(option));

    public bool Equals(ChoiceVector other) => Options.SequenceEqual(other.Options);
    public override bool Equals(object? obj) => obj is ChoiceVector other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var option in Options)
        {
            hash.Add(option);
        }
        return hash.ToHashCode();
    }

    public static bool operator ==(ChoiceVector left, ChoiceVector right) => left.Equals(right);
    public static bool operator !=(ChoiceVector left, ChoiceVector right) => !left.Equals(right);

    public override string ToString() => string.Join(" + ", Options.Select(option => option.Value));
}
