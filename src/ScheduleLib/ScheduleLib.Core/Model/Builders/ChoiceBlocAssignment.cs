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
            EnsureDisjoint(group.Name, declarations, FullNamesOf);
            group.ChoiceBlocs = [.. declarations.Select(ToChoiceBloc)];
        }
        return;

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

        IEnumerable<string> FullNamesOf(CurriculumOptionDeclaration option)
        {
            return FindCourses(option.CourseNames)
                .Select(course => s.Courses.Ref(course.Id).Names[0])
                .Distinct(StringComparer.Ordinal);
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
            .SelectMany(NamesOfCourse)
            .ToLookup(
                keySelector: entry => entry.Name,
                elementSelector: entry => entry.Id,
                StringComparer.Ordinal);

        static IEnumerable<(string Name, CourseId Id)> NamesOfCourse(Course course, int index)
        {
            var id = new CourseId(index);
            return course.Names.Select(name => (Name: name, Id: id));
        }
    }

    /// <param name="fullNamesOf">
    /// One name for each course of an option, because two options can name the same course differently.
    /// </param>
    private static void EnsureDisjoint(
        string groupName,
        ChoiceBlocDeclaration[] declarations,
        Func<CurriculumOptionDeclaration, IEnumerable<string>> fullNamesOf)
    {
        var options = declarations.SelectMany(bloc => bloc.Options)
            .ToArray();
        EnsureUnique(ChoiceBlocAmbiguityKind.Bloc, declarations.Select(bloc => bloc.Name));
        EnsureUnique(ChoiceBlocAmbiguityKind.Option, declarations.SelectMany(SelectableValues));
        EnsureUnique(ChoiceBlocAmbiguityKind.Course, options.SelectMany(option => option.CourseNames));
        EnsureUnique(ChoiceBlocAmbiguityKind.Course, options.SelectMany(fullNamesOf));
        return;

        static IEnumerable<string> SelectableValues(ChoiceBlocDeclaration bloc)
        {
            return bloc.Options
                .Select(option => option.Value)
                .Append(bloc.Declined)
                .Where(value => value != Alternative.All)
                .Select(value => value.Value!);
        }

        void EnsureUnique(ChoiceBlocAmbiguityKind kind, IEnumerable<string> values)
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

public enum ChoiceBlocAmbiguityKind
{
    Bloc,
    Option,
    Course,
}

/// <summary>
/// Two choice bloc declarations that cover one group share a name, an option or a course, so a
/// lesson could not be attributed to a single choice.
/// </summary>
public sealed class AmbiguousChoiceBlocException : ScheduleBuildException
{
    internal AmbiguousChoiceBlocException(
        string groupName,
        ChoiceBlocAmbiguityKind kind,
        string value)
        : base($"The choice blocs of group '{groupName}' declare '{value}' ({kind}) more than once.")
    {
        GroupName = groupName;
        Kind = kind;
        Value = value;
    }

    public string GroupName { get; }
    public ChoiceBlocAmbiguityKind Kind { get; }
    public string Value { get; }
}
