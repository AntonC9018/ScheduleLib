using System.Text;
using ScheduleLib;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.Generation;
using ScheduleLib.Generation.Ics;
using ScheduleService.Timetables;

namespace ScheduleService.Calendars;

/// <summary>Writes the lessons of a selection as a calendar that other applications subscribe to.</summary>
public sealed class LessonCalendar(AcademicCalendar calendar)
{
    private readonly LessonTypeDisplayHandler _lessonTypes = new();

    public byte[] Write(LessonSelection selection, string name, DateTimeOffset changedAt)
    {
        var events = selection.Find(day: null)
            .SelectMany(lesson => CreateEvents(selection, lesson))
            .OrderBy(lessonEvent => lessonEvent.Start)
            .ToArray();
        return IcsCalendarWriter.Write(new()
        {
            Name = name,
            Events = events,
            ChangedAt = changedAt,
        });
    }

    private IEnumerable<IcsEvent> CreateEvents(LessonSelection selection, IndexedLesson indexed)
    {
        var lesson = indexed.Lesson;
        var summary = Summarize(lesson, selection.Group?.Group.Group.Name);
        var description = Describe(lesson, selection);
        return selection.TeachingDatesOf(indexed)
            .SelectMany(range => calendar.DatesOf(lesson, range))
            .Distinct()
            .Select(date => new IcsEvent
            {
                Summary = summary,
                Description = description,
                Location = lesson.Room,
                Start = new(date, lesson.Start),
                End = new(date, lesson.End),
            });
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
        if (selection.Group is null)
        {
            var groups = lesson.Attendance.Select(attendance => attendance.Group)
                .Distinct();
            return string.Join(", ", groups);
        }
        if (lesson.Teachers.IsEmpty)
        {
            return null;
        }
        return string.Join(", ", lesson.Teachers);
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
