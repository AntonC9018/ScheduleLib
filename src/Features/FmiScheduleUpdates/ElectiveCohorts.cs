using ScheduleLib.Import.Pdf;
using ScheduleLib.Parsing;
using ScheduleLib;
using ScheduleLib.Builders;
using ScheduleLib.ScheduleDefaults;

namespace FmiScheduleUpdates;

// Temporary adaptation of course-specific cohorts to the existing alternatives
// dimension. Common lectures are copied into each cohort, independently of the
// numeric laboratory subgroups and UI/GA2D specializations.
public sealed class ElectiveCohorts
{
    private readonly ScheduleImportContext _context;
    private readonly Dictionary<GroupId, HashSet<Alternative>> _byGroup = new();
    private readonly CourseId _course;
    private static readonly Alternative BaseAlternative = new("Antreprenoriat inovativ");

    public ElectiveCohorts(ScheduleImportContext context, IEnumerable<PdfScheduleCell> cells)
    {
        _context = context;
        _course = context.GetOrAddCourse("Antreprenoriat inovativ".AsMemory());
        foreach (var cell in cells.Where(c => c.Alternative is not null))
        {
            foreach (var group in cell.Groups)
            {
                var id = context.Schedule.Group(group).Id;
                if (!_byGroup.TryGetValue(id, out var alternatives))
                {
                    alternatives = [];
                    _byGroup.Add(id, alternatives);
                }
                alternatives.Add(new Alternative(cell.Alternative!));
            }
        }
        SplitConfig = CreateSplitConfig(
            context.Schedule.ImplicitSplitConfig ?? Config.ImplicitSplitConfig,
            _byGroup.Values.SelectMany(alternatives => alternatives));
    }

    /// <summary>
    /// Students of the base option attend one cohort of it, so the cohorts are options next to the
    /// others of its bloc.
    /// </summary>
    public static ImplicitSplitConfig CreateSplitConfig(
        ImplicitSplitConfig original,
        IEnumerable<Alternative> cohorts)
    {
        var cohortOptions = cohorts.Distinct()
            .Select(cohort => new CurriculumOptionDeclaration(cohort, CourseNames: []))
            .ToArray();
        var config = new ImplicitSplitConfigBuilder();
        foreach (var scope in original.Scopes)
        {
            config.Scope(copy =>
            {
                copy.StudyYear = scope.StudyYear;
                copy.Grade = scope.Grade;
                copy.Faculty = scope.Faculty;
                copy.AttendanceMode = scope.AttendanceMode;
                copy.Qualification = scope.Qualification;
                foreach (var (name, value) in scope.SpecializationCourses)
                {
                    copy.Specialization(name, value);
                }
                foreach (var (name, value) in scope.AlternativeCourses)
                {
                    if (value != BaseAlternative)
                    {
                        copy.Alternative(name, value);
                    }
                }
                foreach (var bloc in scope.ChoiceBlocs)
                {
                    copy.ChoiceBloc(WithCohorts(bloc));
                }
            });
        }
        return config.Build();

        ChoiceBlocDeclaration WithCohorts(ChoiceBlocDeclaration bloc)
        {
            if (bloc.Options.All(option => option.Value != BaseAlternative))
            {
                return bloc;
            }
            // An earlier source of the same schedule may have introduced some of them.
            return bloc.WithOptions(bloc.Options.UnionBy(cohortOptions, option => option.Value));
        }
    }

    public ImplicitSplitConfig SplitConfig { get; }

    public void Add(ImportedLessonInput input)
    {
        if (_context.GetOrAddCourse(input.Lesson.LessonName) != _course)
        {
            if (input.Alternative.Value is not null)
            {
                throw new FormatException("Cohort annotation on an unexpected course.");
            }
            _context.AddOrMergeLesson(input);
            return;
        }
        if (input.Alternative.Value is not null)
        {
            _context.AddOrMergeLesson(input);
            return;
        }
        foreach (var group in input.Groups)
        {
            if (_byGroup.TryGetValue(group, out var alternatives))
            {
                foreach (var alternative in alternatives)
                {
                    _context.AddOrMergeLesson(input with
                    {
                        Groups = [group],
                        Alternative = alternative,
                    });
                }
            }
            else
            {
                _context.AddOrMergeLesson(input with
                {
                    Groups = [group],
                    Alternative = BaseAlternative,
                });
            }
        }
    }
}
