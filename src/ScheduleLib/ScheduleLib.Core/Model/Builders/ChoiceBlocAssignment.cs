using System.Collections.Immutable;

namespace ScheduleLib.Builders;

public static partial class ScheduleBuilderHelper
{
    /// <summary>
    /// Runs after <c>AssignImplicitSplits</c>, which rejects a study year that no scope can match.
    /// </summary>
    private static void AssignChoiceBlocs(this ScheduleBuilder s)
    {
        if (s.ImplicitSplitConfig is not { } config)
        {
            return;
        }
        var studyYear = s.GroupParseContext?.CurrentStudyYear;
        var courseIds = CourseIdsByName(s);
        foreach (var group in s.Groups.List)
        {
            var declarations = config.Scopes
                .Where(scope => scope.Matches(studyYear, group.Category))
                .SelectMany(scope => scope.ChoiceBlocs)
                .ToArray();
            EnsureDisjoint(group.Name, declarations);
            group.ChoiceBlocs = [.. declarations.Select(ToChoiceBloc)];
        }

        ChoiceBloc ToChoiceBloc(ChoiceBlocDeclaration declaration)
        {
            return new(
                declaration.Name,
                options:
                [
                    .. declaration.Options.Select(option => new CurriculumOption(
                        option.Value,
                        Courses: FindCourses(option.CourseNames))),
                ],
                declined: declaration.Declined);
        }

        ImmutableArray<CourseId> FindCourses(ImmutableArray<string> names)
        {
            return
            [
                .. names.SelectMany(name => courseIds[name])
                    .Distinct(),
            ];
        }
    }

    private static ILookup<string, CourseId> CourseIdsByName(ScheduleBuilder s)
    {
        return s.Courses.List
            .SelectMany((course, index) => course.Names.Select(name => (Name: name, Id: new CourseId(index))))
            .ToLookup(
                keySelector: entry => entry.Name,
                elementSelector: entry => entry.Id,
                StringComparer.Ordinal);
    }

    private static void EnsureDisjoint(string groupName, ChoiceBlocDeclaration[] declarations)
    {
        EnsureUnique("bloc", declarations.Select(bloc => bloc.Name));
        EnsureUnique("option", declarations.SelectMany(SelectableValues));
        EnsureUnique(
            "course",
            declarations.SelectMany(bloc => bloc.Options)
                .SelectMany(option => option.CourseNames));
        return;

        static IEnumerable<string> SelectableValues(ChoiceBlocDeclaration bloc)
        {
            return bloc.Options
                .Select(option => option.Value)
                .Append(bloc.Declined)
                .Where(value => value != Alternative.All)
                .Select(value => value.Value!);
        }

        void EnsureUnique(string kind, IEnumerable<string> values)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in values)
            {
                if (!seen.Add(value))
                {
                    throw new AmbiguousChoiceBlocException(
                        groupName: groupName,
                        kind: kind,
                        value: value);
                }
            }
        }
    }
}

/// <summary>
/// Two choice bloc declarations that cover one group share a name, an option or a course, so a
/// lesson could not be attributed to a single choice.
/// </summary>
public sealed class AmbiguousChoiceBlocException : ScheduleBuildException
{
    internal AmbiguousChoiceBlocException(
        string groupName,
        string kind,
        string value)
        : base($"The choice blocs of group '{groupName}' declare the {kind} '{value}' more than once.")
    {
        GroupName = groupName;
        Kind = kind;
        Value = value;
    }

    public string GroupName { get; }
    public string Kind { get; }
    public string Value { get; }
}
