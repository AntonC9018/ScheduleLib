using System.Collections.Immutable;
using FmiScheduleUpdates;
using ScheduleLib;

namespace ScheduleService.Timetables;

/// <summary>Turns imported lessons with dates, and exams, into those of a <see cref="Timetable"/>.</summary>
internal sealed class DatedLessonProjection(
    Schedule schedule,
    Func<ImmutableArray<TeacherId>, IEnumerable<string>> teacherNames)
{
    public ImmutableArray<TimetableLesson> CreateLessons(ImmutableArray<DatedLesson> lessons)
    {
        return Create(
            lessons.Where(lesson => lesson.Type != LessonType.Exam),
            (_, attendance) => [CreateAttendance(attendance)]);
    }

    /// <param name="lessons">All lessons with dates.</param>
    /// <param name="groups">The groups with the choices that their lessons show.</param>
    /// <param name="weekly">Their weekly lessons, which say what the options of a course are.</param>
    public ImmutableArray<TimetableLesson> CreateExams(
        ImmutableArray<DatedLesson> lessons,
        ImmutableArray<TimetableGroup> groups,
        ImmutableArray<TimetableLesson> weekly)
    {
        var examAttendance = new ExamAttendance(groups, weekly);
        return Create(
            lessons.Where(lesson => lesson.Type == LessonType.Exam),
            (course, attendance) => examAttendance.Of(course, CreateAttendance(attendance)));
    }

    private ImmutableArray<TimetableLesson> Create(
        IEnumerable<DatedLesson> lessons,
        Func<string, DatedAttendance, IEnumerable<LessonAttendance>> createAttendance)
    {
        return
        [
            .. lessons.Select(Create)
                .GroupBy(lesson => LessonFields.DescribePlace(lesson))
                .Select(MergeParts),
        ];

        TimetableLesson Create(DatedLesson lesson)
        {
            var course = schedule.Get(lesson.Course).FullName;
            return new()
            {
                Id = "",
                Date = lesson.Date,
                Day = lesson.Date.DayOfWeek,
                Slot = lesson.Slot,
                Start = lesson.Start,
                End = lesson.End,
                Parity = null,
                Course = course,
                Type = lesson.Type,
                Teachers = [.. teacherNames(lesson.Teachers)],
                Room = DescribeRooms(lesson.Rooms),
                Attendance = [.. lesson.Attendance.SelectMany(attendance => createAttendance(course, attendance))],
            };
        }

        static TimetableLesson MergeParts(IGrouping<string, TimetableLesson> parts)
        {
            var attendance = parts.SelectMany(part => part.Attendance);
            return parts.First() with
            {
                Attendance = LessonAttendance.Merge(attendance),
            };
        }
    }

    private string? DescribeRooms(ImmutableArray<RoomId> rooms)
    {
        if (rooms.IsEmpty)
        {
            return null;
        }
        var names = rooms.Select(room => schedule.Get(room));
        return string.Join(", ", names);
    }

    private LessonAttendance CreateAttendance(DatedAttendance attendance)
    {
        var group = schedule.Get(attendance.Group).Name;
        if (attendance.SubGroup == SubGroup.All)
        {
            return new(group, Options: []);
        }
        var choice = SubGroupChoice.NameFor(attendance.SubGroup);
        var option = new SelectedOption(Choice: choice, Option: attendance.SubGroup.Value!);
        return new(group, [option]);
    }
}

/// <summary>Finds which students of a group have an exam.</summary>
internal sealed class ExamAttendance
{
    private readonly ImmutableHashSet<GroupChoice> _choices;
    private readonly ILookup<GroupCourse, LessonAttendance> _lessons;

    public ExamAttendance(ImmutableArray<TimetableGroup> groups, ImmutableArray<TimetableLesson> weekly)
    {
        var choices = groups.SelectMany(
            collectionSelector: group => group.Choices,
            resultSelector: (group, choice) => new GroupChoice(Group: group.Name, Choice: choice.Name));
        _choices = [.. choices];
        _lessons = weekly
            .SelectMany(
                collectionSelector: lesson => lesson.Attendance,
                resultSelector: (lesson, attendance) => (lesson.Course, Attendance: attendance))
            .ToLookup(
                keySelector: pair => new GroupCourse(Group: pair.Attendance.Group, Course: pair.Course),
                elementSelector: pair => pair.Attendance);
    }

    private readonly record struct GroupChoice(string Group, string Choice);

    private readonly record struct GroupCourse(string Group, string Course);

    /// <param name="course">The course of the exam.</param>
    /// <param name="stated">What the exam timetable says about a group.</param>
    public IEnumerable<LessonAttendance> Of(string course, LessonAttendance stated)
    {
        // A student couldn't say that they have an option which no lesson of the group mentions.
        var options = stated.Options
            .Where(option => _choices.Contains(new(Group: stated.Group, Choice: option.Choice)))
            .ToImmutableArray();
        return FindOptionsOf(course: course, group: stated.Group)
            .Select(optionsOfCourse => new LessonAttendance(stated.Group, [.. options, .. optionsOfCourse]));
    }

    /// <summary>
    /// The options whose students have lessons of the course, when nobody else in the group has any.
    /// A choice that only splits the group, such as a subgroup, doesn't excuse anyone from the exam.
    /// </summary>
    private IEnumerable<ImmutableArray<SelectedOption>> FindOptionsOf(string course, string group)
    {
        var attendance = _lessons[new(Group: group, Course: course)].ToArray();
        if (attendance.Length == 0)
        {
            return [[]];
        }

        var choices = attendance.SelectMany(part => part.Options)
            .Select(option => option.Choice)
            .Where(choice => !SubGroupChoice.IsSplit(choice))
            .Where(EveryoneHasOptionOf)
            .ToHashSet();
        return attendance.Select(FindSharedOptions)
            .DistinctBy(options => string.Join('|', options));

        bool EveryoneHasOptionOf(string choice)
        {
            return attendance.All(part => HasOptionOf(part, choice));
        }

        static bool HasOptionOf(LessonAttendance part, string choice)
        {
            return part.Options.Any(option => option.Choice == choice);
        }

        ImmutableArray<SelectedOption> FindSharedOptions(LessonAttendance part)
        {
            return [.. part.Options.Where(option => choices.Contains(option.Choice))];
        }
    }
}
