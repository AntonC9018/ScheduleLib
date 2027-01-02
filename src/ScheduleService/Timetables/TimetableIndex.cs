using System.Collections.Frozen;
using System.Collections.Immutable;
using ScheduleLib.Dates;

namespace ScheduleService.Timetables;

/// <summary>
/// A timetable arranged for requests. A request looks only at the lessons of its group, its teacher
/// its day or its date. Nothing in it changes after it is built.
/// </summary>
public sealed class TimetableIndex
{
    private readonly FrozenDictionary<string, IndexedGroup> _groups;
    private readonly FrozenDictionary<string, IndexedTeacher> _teachers;
    private readonly ILookup<string, IndexedTeacher> _teachersByLastName;

    public Timetable Timetable { get; }
    public LessonSchedule<IndexedLesson> Lessons { get; }

    /// <summary>The teaching periods of all groups.</summary>
    public ImmutableArray<SemesterDateRange> TeachingPeriods { get; }

    /// <summary>The exam periods of all groups.</summary>
    public ImmutableArray<SemesterDateRange> ExamPeriods { get; }

    /// <summary>Groups whose weekly lessons have no dates.</summary>
    public ImmutableArray<string> GroupsWithoutTeachingDates { get; }

    public TimetableIndex(Timetable timetable)
    {
        Timetable = timetable;
        TeachingPeriods = Distinct(timetable.Groups.SelectMany(group => group.TeachingPeriods));
        ExamPeriods = Distinct(timetable.Groups.SelectMany(group => group.ExamPeriods));

        var teachingPeriods = timetable.Groups.ToDictionary(
            keySelector: group => group.Name,
            elementSelector: group => group.TeachingPeriods);
        ImmutableArray<IndexedLesson> lessons =
        [
            .. timetable.Lessons.Select(lesson => new IndexedLesson(lesson, FindTeachingPeriods(lesson))),
        ];
        Lessons = new(lessons, lesson => lesson.Lesson);

        var lessonsOfGroups = Lookup(lesson => lesson.Attendance.Select(attendance => attendance.Group));
        _groups = timetable.Groups
            .Select(group => new IndexedGroup(group, lessonsOfGroups[group.Name]))
            .ToFrozenDictionary(
                keySelector: group => LookupKey.Of(group.Group.Name),
                elementSelector: group => group);
        GroupsWithoutTeachingDates =
        [
            .. timetable.Groups.Where(group => Group(group.Name).LacksTeachingDates)
                .Select(group => group.Name),
        ];

        var lessonsOfTeachers = Lookup(lesson => lesson.Teachers);
        var teachers = timetable.Teachers
            .Select(teacher => new IndexedTeacher(teacher, lessonsOfTeachers[teacher]))
            .ToArray();
        _teachers = teachers.ToFrozenDictionary(
            keySelector: teacher => LookupKey.Of(teacher.Name),
            elementSelector: teacher => teacher);
        _teachersByLastName = teachers.ToLookup(
            keySelector: teacher => LookupKey.Of(teacher.LastName),
            elementSelector: teacher => teacher);

        ILookup<string, IndexedLesson> Lookup(Func<TimetableLesson, IEnumerable<string>> namesOf)
        {
            return lessons
                .SelectMany(
                    collectionSelector: lesson => namesOf(lesson.Lesson)
                        .Distinct(),
                    resultSelector: (lesson, name) => (Name: name, Lesson: lesson))
                .ToLookup(keySelector: pair => pair.Name, elementSelector: pair => pair.Lesson);
        }

        ImmutableArray<SemesterDateRange> FindTeachingPeriods(TimetableLesson lesson)
        {
            return Distinct(lesson.Attendance.SelectMany(attendance => teachingPeriods[attendance.Group]));
        }

        static ImmutableArray<SemesterDateRange> Distinct(IEnumerable<SemesterDateRange> periods)
        {
            return
            [
                .. periods.Distinct()
                    .OrderBy(period => period.Start)
                    .ThenBy(period => period.EndInclusive),
            ];
        }
    }

    public IndexedGroup Group(string name)
    {
        if (_groups.TryGetValue(LookupKey.Of(name), out var group))
        {
            return group;
        }
        throw new UnknownGroupException(name);
    }

    /// <param name="name">The full name, or the last name when no other teacher has it.</param>
    public IndexedTeacher Teacher(string name)
    {
        var key = LookupKey.Of(name);
        if (_teachers.TryGetValue(key, out var teacher))
        {
            return teacher;
        }

        var namesakes = _teachersByLastName[key].ToArray();
        return namesakes switch
        {
            [] => throw new UnknownTeacherException(name),
            [var only] => only,
            _ => throw new AmbiguousTeacherException(name, namesakes.Select(namesake => namesake.Name)),
        };
    }
}

/// <param name="Lesson">The lesson of the timetable.</param>
/// <param name="TeachingPeriods">The teaching periods of the groups that attend.</param>
public sealed record IndexedLesson(TimetableLesson Lesson, ImmutableArray<SemesterDateRange> TeachingPeriods);

public sealed class IndexedTeacher
{
    public IndexedTeacher(string name, IEnumerable<IndexedLesson> lessons)
    {
        Name = name;
        Lessons = new(lessons, lesson => lesson.Lesson);
    }

    public string Name { get; }
    public string LastName => Name.Split(' ')[^1];
    public LessonSchedule<IndexedLesson> Lessons { get; }
}
