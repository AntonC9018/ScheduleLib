using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;

namespace ScheduleService.Timetables;

/// <summary>
/// Creates ids for lessons that nothing is known about yet. They follow from what the lessons say,
/// so the same timetable gets the same ids on another machine.
/// </summary>
public sealed class LessonIds
{
    private const int Length = 12;
    private readonly Term _term;
    private readonly HashSet<string> _taken;

    /// <param name="term">The semester of the lessons.</param>
    /// <param name="taken">The ids that other lessons of the semester have.</param>
    public LessonIds(Term term, IEnumerable<string> taken)
    {
        _term = term;
        _taken = [.. taken];
    }

    public static ImmutableArray<TimetableLesson> AssignAll(Term term, IEnumerable<TimetableLesson> lessons)
    {
        var ids = new LessonIds(term, taken: []);
        return [.. lessons.Select(ids.Assign)];
    }

    public TimetableLesson Assign(TimetableLesson lesson)
    {
        for (int attempt = 0;; attempt++)
        {
            var id = CreateId(lesson, attempt);
            if (_taken.Add(id))
            {
                return lesson with
                {
                    Id = id,
                };
            }
        }
    }

    private string CreateId(TimetableLesson lesson, int attempt)
    {
        var description = LessonFields.Describe(lesson);
        var source = Encoding.UTF8.GetBytes($"{_term.StudyYear}\n{_term.Semester}\n{attempt}\n{description}");
        var hash = SHA256.HashData(source);
        return Convert.ToHexStringLower(hash)[..Length];
    }
}
