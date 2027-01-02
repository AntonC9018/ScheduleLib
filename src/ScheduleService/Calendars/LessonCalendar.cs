using System.Text;
using Microsoft.Extensions.Options;
using ScheduleLib;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.Generation;
using ScheduleLib.Generation.Ics;
using ScheduleService.Timetables;

namespace ScheduleService.Calendars;

/// <summary>Writes the lessons of a selection as a calendar that other applications subscribe to.</summary>
public sealed class LessonCalendar(AcademicCalendar calendar, IOptions<ServiceOptions> options)
{
    private readonly LessonTypeDisplayHandler _lessonTypes = new();

    public byte[] Write(LessonSelection selection, string name, DateTimeOffset changedAt)
    {
        var weekly = selection.FindWeekly(day: null)
            .SelectMany(lesson => CreateWeeklyEvents(selection, lesson));
        var dated = selection.FindDated(date: null)
            .Select(lesson => CreateDatedEvent(selection, lesson.Lesson));
        var events = weekly.Concat(dated)
            .OrderBy(lessonEvent => lessonEvent.Start)
            .ToArray();
        return IcsCalendarWriter.Write(new()
        {
            Name = name,
            Events = events,
            ChangedAt = changedAt,
            RefreshInterval = options.Value.RefreshInterval,
        });
    }

    private IEnumerable<IcsEvent> CreateWeeklyEvents(LessonSelection selection, IndexedLesson indexed)
    {
        var lesson = indexed.Lesson;
        return selection.TeachingPeriodsOf(indexed)
            .SelectMany(period => calendar.DatesOf(lesson, period))
            .Distinct()
            .Select(date =>
            {
                // A lesson that moves to another day of the week stays the same event.
                var week = date.AddDays(-date.DayOfWeek.FromMonday());
                var place = new EventPlace(date, $"{lesson.Id}-{week:yyyyMMdd}");
                return CreateEvent(
                    selection,
                    lesson,
                    place);
            });
    }

    private IcsEvent CreateDatedEvent(LessonSelection selection, TimetableLesson lesson)
    {
        var place = new EventPlace(lesson.Date!.Value, lesson.Id);
        return CreateEvent(
            selection,
            lesson,
            place);
    }

    private readonly record struct EventPlace(DateOnly Date, string Id);

    private IcsEvent CreateEvent(
        LessonSelection selection,
        TimetableLesson lesson,
        EventPlace place)
    {
        return new()
        {
            Uid = $"{place.Id}@schedulelib",
            Summary = Summarize(lesson, selection.Group?.Group.Group.Name),
            Description = Describe(lesson, selection),
            Location = lesson.Room,
            Start = new(place.Date, lesson.Start),
            End = new(place.Date, lesson.LikelyEnd),
        };
    }

    private string Summarize(TimetableLesson lesson, string? group)
    {
        var options = lesson.Attendance.Where(attendance => group is null || attendance.Group == group)
            .SelectMany(attendance => attendance.Options)
            .Select(option => option.Option)
            .Where(option => option != lesson.Course)
            .Distinct()
            .ToArray();
        var summary = new StringBuilder();
        if (options.Length > 0)
        {
            summary.AppendJoin(", ", options);
            summary.Append(": ");
        }
        summary.Append(lesson.Course);
        if (FindTypeName(lesson.Type) is { } typeName)
        {
            summary.Append($" ({typeName})");
        }
        return summary.ToString();
    }

    private string? FindTypeName(LessonType type)
    {
        if (type == LessonType.None)
        {
            return null;
        }
        var name = _lessonTypes.Get(type);
        return name;
    }

    private static string? Describe(TimetableLesson lesson, LessonSelection selection)
    {
        string[] lines =
        [
            string.Join(", ", FindPeople()),
            DescribeParity(lesson.Parity),
        ];
        var description = string.Join('\n', lines.Where(line => line.Length > 0));
        if (description.Length == 0)
        {
            return null;
        }
        return description;

        IEnumerable<string> FindPeople()
        {
            if (selection.Group is not null)
            {
                return lesson.Teachers;
            }
            return lesson.Attendance.Select(attendance => attendance.Group)
                .Distinct();
        }
    }

    private static string DescribeParity(Parity? parity)
    {
        return parity switch
        {
            Parity.OddWeek => "Săptămâni impare",
            Parity.EvenWeek => "Săptămâni pare",
            _ => "",
        };
    }

    public static string NameFor(LessonSelection selection, Term term)
    {
        if (selection.Group is { } group)
        {
            var timetableGroup = group.Group.Group;
            int semester = term.Semester.NumberInStudy(new(timetableGroup.Grade));
            return $"Orar {timetableGroup.Name} Sem {semester}";
        }
        if (selection.Teacher is { } teacher)
        {
            return $"Orar {teacher.Name}";
        }
        throw new CalendarWithoutOwnerException();
    }
}

public sealed class CalendarWithoutOwnerException()
    : RequestException("A calendar needs a group or a teacher.", StatusCodes.Status400BadRequest);
