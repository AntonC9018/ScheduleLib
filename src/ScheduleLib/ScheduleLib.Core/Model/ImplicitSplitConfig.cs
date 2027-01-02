using System.Collections.Immutable;

namespace ScheduleLib;

/// <summary>
/// Configures the implicit split dimensions of groups: courses whose lessons belong to a
/// specialization or an alternative even though the schedule source does not say so.
/// Scopes are matched per study year and group category. A lesson receives a value only
/// when every group it belongs to matches a scope; lessons shared with groups outside
/// every scope stay unattributed.
/// Scopes also declare the choice blocs of their groups. Blocs belong to the group and don't
/// change its lessons, so a lesson shared by two programs can be an option of each.
/// </summary>
public sealed class ImplicitSplitConfig
{
    internal ImplicitSplitConfig(List<ImplicitSplitScope> scopes)
    {
        Scopes = scopes.ToArray();
    }

    public IReadOnlyList<ImplicitSplitScope> Scopes { get; }
}

public sealed class ImplicitSplitScope
{
    internal ImplicitSplitScope(
        StudyYear? studyYear,
        Grade? grade,
        Faculty? faculty,
        AttendanceMode? attendanceMode,
        QualificationType? qualification,
        Dictionary<string, Specialization> specializationCourses,
        Dictionary<string, Alternative> alternativeCourses,
        List<ChoiceBlocDeclaration> choiceBlocs)
    {
        StudyYear = studyYear;
        Grade = grade;
        Faculty = faculty;
        AttendanceMode = attendanceMode;
        Qualification = qualification;
        SpecializationCourses = new Dictionary<string, Specialization>(specializationCourses, StringComparer.Ordinal);
        AlternativeCourses = new Dictionary<string, Alternative>(alternativeCourses, StringComparer.Ordinal);
        ChoiceBlocs = [.. choiceBlocs];
    }

    public StudyYear? StudyYear { get; }
    public Grade? Grade { get; }
    public Faculty? Faculty { get; }
    public AttendanceMode? AttendanceMode { get; }
    public QualificationType? Qualification { get; }

    /// <summary>A course matches when any of its names equals the key.</summary>
    public IReadOnlyDictionary<string, Specialization> SpecializationCourses { get; }

    /// <summary>A course matches when any of its names equals the key.</summary>
    public IReadOnlyDictionary<string, Alternative> AlternativeCourses { get; }

    public ImmutableArray<ChoiceBlocDeclaration> ChoiceBlocs { get; }

    /// <summary>
    /// A null <paramref name="currentStudyYear"/> matches no year-pinned scope;
    /// only scopes with a null <see cref="StudyYear"/> can match.
    /// </summary>
    public bool Matches(
        StudyYear? currentStudyYear,
        GroupCategory group)
    {
        if (StudyYear is { } year && currentStudyYear != year)
        {
            return false;
        }
        if (Grade is { } g && group.Grade != g)
        {
            return false;
        }
        if (Faculty is { } f && group.Faculty != f)
        {
            return false;
        }
        if (AttendanceMode is { } a && group.AttendanceMode != a)
        {
            return false;
        }

        if (Qualification is { } q && group.QualificationType != q)
        {
            return false;
        }

        return true;
    }

    public ImplicitSplitScope WithChoices(
        IEnumerable<KeyValuePair<string, Alternative>> alternativeCourses,
        IEnumerable<ChoiceBlocDeclaration> choiceBlocs)
    {
        var specializationCourses = new Dictionary<string, Specialization>(SpecializationCourses);
        var ownAlternativeCourses = new Dictionary<string, Alternative>(alternativeCourses);
        return new(
            StudyYear,
            Grade,
            Faculty,
            AttendanceMode,
            Qualification,
            specializationCourses,
            ownAlternativeCourses,
            [.. choiceBlocs]);
    }
}

/// <summary>
/// Mirrors <see cref="SpecializationRegistryBuilder"/>: one <c>Scope</c> call per group
/// category, with the course mappings declared inside the scope.
/// </summary>
public sealed class ImplicitSplitConfigBuilder
{
    private readonly List<ImplicitSplitScope> _scopes = new();

    public void Scope(Action<ImplicitSplitScopeBuilder> configure)
    {
        var builder = new ImplicitSplitScopeBuilder();
        configure(builder);
        Scope(builder.Build());
    }

    public void Scope(ImplicitSplitScope scope)
    {
        _scopes.Add(scope);
    }

    public ImplicitSplitConfig Build()
    {
        return new(_scopes);
    }
}

/// <summary>
/// Fields left null match every value in that category, like
/// <see cref="GroupSelectorBuilder"/>.
/// </summary>
public sealed class ImplicitSplitScopeBuilder
{
    public StudyYear? StudyYear { get; set; }
    public Grade? Grade { get; set; }
    public Faculty? Faculty { get; set; }
    public AttendanceMode? AttendanceMode { get; set; }
    public QualificationType? Qualification { get; set; }

    private readonly Dictionary<string, Specialization> _specializationCourses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Alternative> _alternativeCourses = new(StringComparer.Ordinal);
    private readonly List<ChoiceBlocDeclaration> _choiceBlocs = new();

    public void Specialization(string course, Specialization specialization)
    {
        _specializationCourses[course] = specialization;
    }

    public void Alternative(string course, Alternative alternative)
    {
        _alternativeCourses[course] = alternative;
    }

    public void ChoiceBloc(string name, Action<ChoiceBlocDeclarationBuilder> configure)
    {
        var builder = new ChoiceBlocDeclarationBuilder(name);
        configure(builder);
        ChoiceBloc(builder.Build());
    }

    public void ChoiceBloc(ChoiceBlocDeclaration declaration)
    {
        _choiceBlocs.Add(declaration);
    }

    internal ImplicitSplitScope Build()
    {
        return new(
            StudyYear,
            Grade,
            Faculty,
            AttendanceMode,
            Qualification,
            _specializationCourses,
            _alternativeCourses,
            _choiceBlocs);
    }
}

/// <summary>A course belongs to the option when any of its names equals one of the names here.</summary>
public readonly record struct CurriculumOptionDeclaration(Alternative Value, ImmutableArray<string> CourseNames);

/// <summary>A <see cref="ScheduleLib.ChoiceBloc"/> before its courses are looked up in a schedule.</summary>
public sealed class ChoiceBlocDeclaration
{
    public required string Name { get; init; }
    public required ImmutableArray<CurriculumOptionDeclaration> Options { get; init; }
    public required Alternative Declined { get; init; }

    public ChoiceBlocDeclaration WithOptions(IEnumerable<CurriculumOptionDeclaration> options)
    {
        return new()
        {
            Name = Name,
            Options = [.. options],
            Declined = Declined,
        };
    }
}

public sealed class ChoiceBlocDeclarationBuilder
{
    private readonly string _name;
    private readonly List<CurriculumOptionDeclaration> _options = new();
    private Alternative _declined = Alternative.All;

    internal ChoiceBlocDeclarationBuilder(string name)
    {
        _name = name;
    }

    /// <summary>
    /// Without course names, the option matches the lessons whose alternative has this value.
    /// </summary>
    public void Option(string value, params ImmutableArray<string> courseNames)
    {
        var alternative = new Alternative(value);
        _options.Add(new(alternative, courseNames));
    }

    public void CanDecline(string value)
    {
        _declined = new(value);
    }

    internal ChoiceBlocDeclaration Build()
    {
        return new()
        {
            Name = _name,
            Options = [.. _options],
            Declined = _declined,
        };
    }
}
