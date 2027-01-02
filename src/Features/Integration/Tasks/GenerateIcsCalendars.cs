using System.Collections.Immutable;
using System.Text;
using Anton.Utilities;
using AutoConstructor.Attributes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScheduleLib.Application.Core.Helper;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.Generation;
using ScheduleLib.Generation.Ics;

namespace ScheduleLib.Application.Core;

// Mirrors the PDF set of GeneratePdfsForGroupsAndTeachersTaskHandler: same filters and file names.
// Each weekly lesson is expanded to concrete VEVENTs for the whole semester (no RRULE), so importers
// need no recurrence support. Parity is not printed: concrete dates already encode it.
[AutoConstructor]
public sealed partial class GenerateIcsCalendarsTaskHandler
{
    private readonly ScheduledTimeEventsProvider _eventsProvider;
    private readonly LessonTypeDisplayHandler _lessonTypeDisplay;
    private readonly SpecializationRegistry _specializationRegistry;
    private readonly IOptions<StudyYearOptions> _studyYearOptions;
    private readonly Schedule _schedule;
    private readonly ILogger _logger;

    public readonly struct RunParams
    {
        public OutputDirectory? OutputDirectory { get; init; }
        public CancellationToken CancellationToken { get; init; }

        public Func<string, Func<Stream, CancellationToken, Task>, CancellationToken, Task>? PublishArtifact { get; init; }

        public Action<string>? ReportOmission { get; init; }
    }

    private readonly record struct GroupCalendars(
        Accessor<Group, GroupId> Group,
        ImmutableArray<NamedGroupCombination> Combinations);

    public void Run(RunParams p)
    {
        RunAsync(p)
            .GetAwaiter()
            .GetResult();
    }

    public async Task RunAsync(RunParams p)
    {
        p.CancellationToken.ThrowIfCancellationRequested();
        var semester = _studyYearOptions.Value.Semester;
        var partitionInfoByGroup = _schedule.GetGroupPartitionInfo(_specializationRegistry);

        // Every name is known to be unique before the first file is written.
        var groupCalendars = _schedule.EnumerateGroups()
            .Select(NameCalendars)
            .ToArray();
        foreach (var (g, combinations) in groupCalendars)
        {
            var calendarName = GroupCalendarName(g.Item, semester);

            var groupName = g.Item.Name;
            await WriteGroupCalendar(
                fileName: $"{groupName}.ics",
                calendarName: calendarName,
                new()
                {
                    OneOfGroupIds = [g.Id],
                });

            foreach (var (combination, fileName) in combinations)
            {
                var filter = combination.ToGroupFilter(g.Id);
                await WriteGroupCalendar(
                    fileName: $"{fileName}.ics",
                    calendarName: calendarName,
                    filter);
            }
        }

        var teacherFileNameBuilder = new StringBuilder();
        for (int teacherId = 0; teacherId < _schedule.Teachers.Length; teacherId++)
        {
            var teacher = _schedule.Teachers[teacherId];
            TeacherNameHelper.AsFileName(teacherFileNameBuilder, teacher.PersonName);
            teacherFileNameBuilder.Append(".ics");
            var fileName = teacherFileNameBuilder.ToStringAndClear();

            await WriteCalendar(
                fileName: fileName,
                calendarName: TeacherCalendarName(teacher),
                isTeacherCalendar: true,
                new()
                {
                    TeacherFilter = new()
                    {
                        IncludeIds = [new TeacherId(teacherId)],
                    },
                });
        }
        return;

        GroupCalendars NameCalendars(Accessor<Group, GroupId> g)
        {
            var combinations = partitionInfoByGroup[g.Id].NameCombinations(g.Item.Name);
            return new(g, combinations);
        }

        async Task WriteGroupCalendar(
            string fileName,
            string calendarName,
            GroupFilter groupFilter)
        {
            await WriteCalendar(
                fileName: fileName,
                calendarName: calendarName,
                isTeacherCalendar: false,
                new()
                {
                    GroupFilter = groupFilter,
                });
        }

        async Task WriteCalendar(
            string fileName,
            string calendarName,
            bool isTeacherCalendar,
            ScheduleFilter filter)
        {
            p.CancellationToken.ThrowIfCancellationRequested();
            var filteredSchedule = _schedule.Filter(
                filter
                    .WithLatestPeriod(_schedule)
                    .WithLessonRegularity(LessonRegularity.Weekly));
            if (filteredSchedule.IsEmpty)
            {
                return;
            }

            List<IcsEvent> events;
            try
            {
                events = BuildEvents(filteredSchedule, isTeacherCalendar);
            }
            catch (MissingSemesterDateRangeException e)
            {
                // A group's attendance mode/grade has no semester dates
                // configured (e.g. a new Dual program): skip the calendar
                // instead of failing the whole run. Add the missing range to
                // ScheduleDefaults.SemesterIntervalProvider to cover it.
                var omission = $"Skipping calendar {fileName}: {e.Message}";
                p.ReportOmission?.Invoke(omission);
                _logger.LogWarning(
                    e,
                    "Skipping calendar {File}: {Reason}",
                    fileName,
                    e.Message);
                return;
            }
            if (events.Count == 0)
            {
                return;
            }

            var calendar = new IcsCalendar
            {
                Name = calendarName,
                Events = events,
            };
            if (p.PublishArtifact is { } publish)
            {
                await publish(
                    fileName,
                    Write,
                    p.CancellationToken);
            }
            else
            {
                using var outputFile = p.OutputDirectory!.OpenFile(
                    fileName,
                    FileMode.Create,
                    FileAccess.Write);
                await Write(outputFile, p.CancellationToken);
            }

            Task Write(Stream stream, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                IcsCalendarWriter.Write(stream, calendar);
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }
        }

        List<IcsEvent> BuildEvents(FilteredSchedule filteredSchedule, bool isTeacherCalendar)
        {
            var events = new List<IcsEvent>();
            var timeEvents = _eventsProvider.Get(new()
            {
                Semester = semester,
                Lessons = filteredSchedule.Lessons,
            });
            foreach (var timeEvent in timeEvents)
            {
                p.CancellationToken.ThrowIfCancellationRequested();
                var lesson = filteredSchedule.Source.Get(timeEvent.LessonId);
                var (summary, description) = LessonText(lesson, isTeacherCalendar);

                string? location = null;
                if (lesson.Lesson.Room.IsValid)
                {
                    location = _schedule.Get(lesson.Lesson.Room);
                }

                foreach (var date in timeEvent.Event)
                {
                    p.CancellationToken.ThrowIfCancellationRequested();
                    events.Add(new()
                    {
                        Summary = summary,
                        Description = description,
                        Location = location,
                        Start = new DateTime(date, timeEvent.TimeInterval.Start),
                        End = new DateTime(date, timeEvent.TimeInterval.End),
                    });
                }
            }
            events.Sort(static (a, b) => a.Start.CompareTo(b.Start));
            return events;
        }

        (string Summary, string? Description) LessonText(AnyLessonAccessor lesson, bool isTeacherCalendar)
        {
            var course = _schedule.Get(lesson.Lesson.Course);

            var sb = new StringBuilder();
            string? prefix = lesson.Lesson.GroupPartitionKey.ToDisplayString();
            if (prefix is { } partitionPrefix)
            {
                sb.Append(partitionPrefix);
                sb.Append(": ");
            }
            sb.Append(course.FullName);
            if (_lessonTypeDisplay.Get(lesson.Lesson.Type) is { } lessonType)
            {
                sb.Append(" (");
                sb.Append(lessonType);
                sb.Append(')');
            }
            var summary = sb.ToStringAndClear();

            // Like the PDFs: a group calendar names the teachers, a teacher
            // calendar names the groups attending.
            string? description = null;
            if (isTeacherCalendar)
            {
                if (lesson.Lesson.Groups.Count > 0)
                {
                    description = JoinGroupNames(lesson.Lesson.Groups);
                }
            }
            else if (lesson.Lesson.Teachers.Length > 0)
            {
                description = JoinTeacherNames(lesson.Lesson.Teachers);
            }

            return (summary, description);
        }

        string JoinTeacherNames(ImmutableArray<TeacherId> teacherIds)
        {
            var sb = new StringBuilder();
            bool added = false;
            foreach (var teacherId in teacherIds)
            {
                if (added)
                {
                    sb.Append(", ");
                }
                NameDisplayHelper.Append(new()
                {
                    Output = sb,
                    Name = _schedule.Get(teacherId).PersonName,
                    LastNameFirst = false,
                    InsertSpaceAfterShortName = false,
                    PreferLonger = false,
                });
                added = true;
            }
            return sb.ToStringAndClear();
        }

        string JoinGroupNames(LessonGroups groupIds)
        {
            var sb = new StringBuilder();
            bool added = false;
            foreach (var groupId in groupIds)
            {
                if (added)
                {
                    sb.Append(", ");
                }
                var group = _schedule.Get(groupId);
                sb.Append(group.Name);
                added = true;
            }
            return sb.ToStringAndClear();
        }
    }

    /// <summary>
    /// The calendar display name for a group: the semester number counts from
    /// the start of the group's study, not from the schedule's current year.
    /// </summary>
    public static string GroupCalendarName(Group group, Semester semester)
    {
        return $"Orar {group.Name} Sem {SemesterNumber(group.Grade, semester)}";
    }

    public static string TeacherCalendarName(Teacher teacher)
    {
        return $"Orar {teacher.PersonName}";
    }

    private static int SemesterNumber(Grade grade, Semester semester)
    {
        int semestersThroughGrade = grade.Value * 2;
        int firstSemester = semestersThroughGrade - 1;
        if (semester == Semester.Sem1)
        {
            return firstSemester;
        }

        return firstSemester + 1;
    }
}
