using System.Collections.Immutable;
using ScheduleLib.Dates;
using ScheduleService.Timetables;

namespace ScheduleService.Calendars;

public enum DayStatus
{
    Teaching,
    Holiday,
    OutsideSemester,
}

/// <summary>The lessons that take place on a date.</summary>
public sealed record DaySchedule
{
    public required DateOnly Date { get; init; }
    public required DayStatus Status { get; init; }

    /// <summary>The parity of the week. Null outside of the semester.</summary>
    public required Parity? WeekParity { get; init; }

    public required ImmutableArray<IndexedLesson> Lessons { get; init; }

    public DaySchedule During(TimeOnly time)
    {
        return this with
        {
            Lessons = [.. Lessons.Where(lesson => time >= lesson.Lesson.Start && time < lesson.Lesson.End)],
        };
    }

    public static DaySchedule Create(
        LessonSelection selection,
        DateOnly date,
        AcademicCalendar calendar)
    {
        var parity = calendar.FindParity(date);
        var status = FindStatus();
        return new()
        {
            Date = date,
            Status = status,
            WeekParity = parity,
            Lessons = status == DayStatus.Teaching
                ? FindLessons()
                : [],
        };

        DayStatus FindStatus()
        {
            var isTeachingDate = selection.TeachingDates.Any(range => range.Contains(date));
            if (calendar.IsHoliday(date))
            {
                return DayStatus.Holiday;
            }
            if (!isTeachingDate || parity is null)
            {
                return DayStatus.OutsideSemester;
            }
            return DayStatus.Teaching;
        }

        ImmutableArray<IndexedLesson> FindLessons()
        {
            return
            [
                .. selection.Find(date.DayOfWeek)
                    .Where(lesson => lesson.Lesson.Parity.IsMatch(parity!.Value))
                    .Where(IsInTeachingDates),
            ];
        }

        bool IsInTeachingDates(IndexedLesson lesson)
        {
            return selection.TeachingDatesOf(lesson)
                .Any(range => range.Contains(date));
        }
    }
}
