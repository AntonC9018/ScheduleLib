using System.Collections.Immutable;
using System.Text;
using Anton.Utilities;
using FmiScheduleUpdates;
using ScheduleLib;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.Generation;
using ScheduleLib.ScheduleDefaults;

namespace ScheduleService.Timetables;

/// <summary>Turns an imported schedule into a <see cref="Timetable"/>.</summary>
public sealed class TimetableProjection
{
    private readonly Term _term;
    private readonly ImmutableArray<PublishedPeriod> _periods;
    private readonly ImmutableArray<DatedLesson> _datedLessons;
    private readonly Schedule _schedule;
    private readonly LessonTimeConfig _timeConfig;
    private readonly GroupPartitionInfoByGroup _partitions;
    private readonly CurrentYearSemesterIntervalProvider _semesters = Config.SemesterIntervalProvider();

    private TimetableProjection(
        ImportedFmiSchedule imported,
        Term term,
        ImmutableArray<PublishedPeriod> periods)
    {
        _term = term;
        _periods = periods;
        _datedLessons = imported.DatedLessons;
        _schedule = imported.Schedule;
        _timeConfig = imported.TimeConfig;
        _partitions = _schedule.GetGroupPartitionInfo(Config.SpecializationRegistry);
    }

    /// <param name="imported">The schedule of the semester.</param>
    /// <param name="term">The semester.</param>
    /// <param name="periods">
    /// The published dates. A day group without published teaching dates gets those of the academic
    /// calendar.
    /// </param>
    public static Timetable Create(
        ImportedFmiSchedule imported,
        Term term,
        ImmutableArray<PublishedPeriod> periods)
    {
        var projection = new TimetableProjection(
            imported,
            term,
            periods);
        return projection.Create();
    }

    private Timetable Create()
    {
        if (!_schedule.OneTimeLessons.IsEmpty)
        {
            throw new OneTimeLessonsNotSupportedException(_schedule.OneTimeLessons.Length);
        }

        var weekly = CreateWeeklyLessons();
        var dated = new DatedLessonProjection(_schedule, TeacherNames);
        var datedLessons = dated.CreateLessons(_datedLessons);
        var exams = dated.CreateExams(_datedLessons, weekly);
        var observed = weekly.Concat(datedLessons)
            .Concat(exams)
            .SelectMany(lesson => lesson.Attendance)
            .ToLookup(
                keySelector: attendance => attendance.Group,
                elementSelector: attendance => attendance.Options);
        ImmutableArray<TimetableGroup> groups =
        [
            .. _schedule.EnumerateGroups()
                .Select(group => CreateGroup(group.Id, observed[group.Item.Name]))
                .OrderBy(group => group.Name, StringComparer.Ordinal),
        ];
        return new()
        {
            Term = _term,
            Groups = groups,
            Teachers =
            [
                .. _schedule.EnumerateTeachers()
                    .Select(teacher => DisplayName(teacher.Id))
                    .Distinct()
                    .Order(StringComparer.Ordinal),
            ],
            Lessons = LessonIds.AssignAll(
                _term,
                [.. weekly, .. Order(datedLessons.Concat(exams))]),
        };
    }

    private ImmutableArray<TimetableLesson> CreateWeeklyLessons()
    {
        var lessons = _schedule.EnumerateAllLessons()
            .WhereNotNull(lesson => lesson.Weekly)
            .GroupBy(Place)
            .Select(CreateLesson);
        return [.. Order(lessons)];
    }

    private static IEnumerable<TimetableLesson> Order(IEnumerable<TimetableLesson> lessons)
    {
        return lessons.OrderBy(lesson => lesson.Date)
            .ThenBy(lesson => lesson.Day.FromMonday())
            .ThenBy(lesson => lesson.Start)
            .ThenBy(lesson => lesson.Parity)
            .ThenBy(lesson => lesson.Course, StringComparer.Ordinal)
            .ThenBy(lesson => lesson.Attendance[0].Group, StringComparer.Ordinal)
            .ThenBy(lesson => lesson.Room, StringComparer.Ordinal);
    }

    private readonly record struct LessonPlace(
        WeeklyLessonDate Date,
        CourseId Course,
        LessonType Type,
        RoomId Room,
        string Teachers);

    private LessonPlace Place(WeeklyLessonAccessor accessor)
    {
        ref readonly var lesson = ref accessor.Lesson;
        var teachers = string.Join('|', TeacherNames(lesson.Teachers));
        return new(
            accessor.Date,
            lesson.Course,
            lesson.Type,
            lesson.Room,
            teachers);
    }

    private TimetableLesson CreateLesson(IGrouping<LessonPlace, WeeklyLessonAccessor> parts)
    {
        var place = parts.Key;
        var interval = _timeConfig.GetTimeSlotInterval(place.Date.TimeSlot);
        return new()
        {
            Id = "",
            Date = null,
            Day = place.Date.DayOfWeek,
            Slot = place.Date.TimeSlot.Index + 1,
            Start = interval.Start,
            End = interval.End,
            Parity = place.Date.Parity,
            Course = _schedule.Get(place.Course).FullName,
            Type = place.Type,
            Teachers = [.. TeacherNames(parts.First().Lesson.Teachers)],
            Room = place.Room.IsValid
                ? _schedule.Get(place.Room)
                : null,
            Attendance = CreateAttendance(parts),
        };
    }

    private ImmutableArray<LessonAttendance> CreateAttendance(IEnumerable<WeeklyLessonAccessor> parts)
    {
        var attendance = parts.SelectMany(
            collectionSelector: part => part.Lesson.Groups,
            resultSelector: (part, group) => CreateAttendance(group, part.Lesson));
        return LessonAttendance.Merge(attendance);
    }

    private LessonAttendance CreateAttendance(GroupId groupId, in LessonData lesson)
    {
        var options = ImmutableArray.CreateBuilder<SelectedOption>();
        if (lesson.SubGroup != SubGroup.All)
        {
            options.Add(SubGroupChoice.Select(lesson.SubGroup));
        }

        var partition = _partitions[groupId];
        var specialization = partition.OpenChoices.SpecializationOf(groupId, lesson);
        if (partition.SpecializationActive && specialization != Specialization.All)
        {
            options.Add(new(Choice: SpecializationChoice, Option: specialization.Value!));
        }

        if (_schedule.Get(groupId)
            .FindChoice(lesson) is { } choice)
        {
            if (partition.OpenChoices.Of(groupId)
                .Any(open => open.Bloc == choice.Bloc))
            {
                options.Add(new(Choice: choice.Bloc.Name, Option: choice.Option.Value!));
            }
        }
        var groupName = _schedule.Get(groupId).Name;
        return new(groupName, options.DrainToImmutable());
    }

    private const string SpecializationChoice = "Specializare";

    private TimetableGroup CreateGroup(GroupId groupId, IEnumerable<ImmutableArray<SelectedOption>> observed)
    {
        var group = _schedule.Get(groupId);
        var blocs = _partitions[groupId]
            .OpenChoices.Of(groupId)
            .Select(CreateOpenChoice)
            .ToArray();
        var partitions = observed.SelectMany(options => options)
            .GroupBy(keySelector: option => option.Choice, elementSelector: option => option.Option)
            .ExceptBy(blocs.Select(bloc => bloc.Name), choice => choice.Key)
            .OrderBy(choice => choice.Key, StringComparer.Ordinal)
            .Select(CreatePartition);
        return new()
        {
            Name = group.Name,
            Grade = group.Grade.Value,
            Language = group.Language,
            AttendanceMode = group.AttendanceMode,
            TeachingPeriods = FindTeachingPeriods(groupId),
            ExamPeriods = FindExamPeriods(group),
            Choices = [.. partitions, .. blocs],
        };

        static GroupChoice CreateOpenChoice(OpenChoice open)
        {
            var options = open.Options.Select(option => option.Value!);
            return new(open.Name, [.. options]);
        }

        static GroupChoice CreatePartition(IGrouping<string, string> choice)
        {
            var options = SubGroupChoice.OptionsOf(choice: choice.Key, observed: choice);
            return new(choice.Key, options);
        }
    }

    private ImmutableArray<SemesterDateRange> FindExamPeriods(Group group)
    {
        if (group.AttendanceMode.IsFr())
        {
            return [];
        }
        return FindPublished(PeriodKind.DayExams, group.Grade);
    }

    private ImmutableArray<SemesterDateRange> FindTeachingPeriods(GroupId groupId)
    {
        var group = _schedule.Get(groupId);
        if (group.AttendanceMode.IsFr())
        {
            return FindPublished(PeriodKind.PartTimeTeaching, group.Grade);
        }

        var published = FindPublished(PeriodKind.DayTeaching, group.Grade);
        if (published.IsEmpty && FindConfiguredTeachingDates(groupId) is { } configured)
        {
            return [configured];
        }
        return published;
    }

    private ImmutableArray<SemesterDateRange> FindPublished(PeriodKind kind, Grade grade)
    {
        return
        [
            .. _periods.Where(period => period.Kind == kind && period.Grade == grade.Value)
                .Select(period => period.Dates)
                .Distinct()
                .OrderBy(dates => dates.Start),
        ];
    }

    private SemesterDateRange? FindConfiguredTeachingDates(GroupId groupId)
    {
        SemesterDateRange range;
        try
        {
            range = _semesters.GetSemesterInterval(new()
            {
                Schedule = _schedule,
                GroupId = groupId,
                Semester = _term.Semester,
            });
        }
        catch (MissingSemesterDateRangeException)
        {
            return null;
        }
        if (!_term.IsInStudyYear(range.Start))
        {
            return null;
        }
        return range;
    }

    private IEnumerable<string> TeacherNames(ImmutableArray<TeacherId> teachers)
    {
        return teachers.Select(DisplayName)
            .Order(StringComparer.Ordinal);
    }

    private string DisplayName(TeacherId teacher)
    {
        var name = new StringBuilder();
        NameDisplayHelper.Append(new()
        {
            Output = name,
            Name = _schedule.Get(teacher).PersonName,
        });
        return name.ToString();
    }
}

/// <summary>The choices that the schedule keeps in the subgroup of a lesson.</summary>
internal static class SubGroupChoice
{
    private const string Numeric = "Subgrupă";
    private const string Language = "Limbă";
    private const string Proficiency = "Nivel";
    private const string Other = "Altă subgrupă";

    public static SelectedOption Select(SubGroup subGroup)
    {
        return new(Choice: NameFor(subGroup), Option: subGroup.Value!);
    }

    private static string NameFor(SubGroup subGroup)
    {
        if (NumberHelper.FromRoman(subGroup.Value) is not null)
        {
            return Numeric;
        }
        if (subGroup.IsLanguageSubGroup())
        {
            return Language;
        }
        if (IsProficiency(subGroup))
        {
            return Proficiency;
        }
        return Other;
    }

    public static ImmutableArray<string> OptionsOf(string choice, IEnumerable<string> observed)
    {
        // Lessons for everyone but the beginners also exist without lessons for the beginners.
        if (choice == Proficiency)
        {
            return [SpecialSubGroups.Beginners.Value!, SpecialSubGroups.NonBeginners.Value!];
        }
        return
        [
            .. observed.Distinct()
                .OrderBy(option => NumberHelper.FromRoman(option) ?? 0)
                .ThenBy(option => option, StringComparer.Ordinal),
        ];
    }

    /// <summary>Whether the choice comes from the subgroups of lessons.</summary>
    public static bool IsSplit(string choice) => choice is Numeric or Language or Proficiency or Other;

    private static bool IsProficiency(SubGroup subGroup)
    {
        return subGroup == SpecialSubGroups.Beginners || subGroup == SpecialSubGroups.NonBeginners;
    }
}
