using System.Collections.Immutable;
using ScheduleLib.Dates;
using ScheduleService.Timetables;

namespace ScheduleService.Calendars;

public enum DayStatus
{
    Teaching,
    ExamSession,
    Holiday,
    OutsideSemester,
}

/// <summary>The lessons and exams that take place on a date.</summary>
public sealed record DaySchedule
{
    public required DateOnly Date { get; init; }
    public required DayStatus Status { get; init; }

    /// <summary>The parity of the week. Null when it isn't a week of weekly lessons.</summary>
    public required Parity? WeekParity { get; init; }

    public required ImmutableArray<IndexedLesson> Lessons { get; init; }

    public DaySchedule During(TimeOnly time)
    {
        return this with
        {
            Lessons = [.. Lessons.Where(lesson => time >= lesson.Lesson.Start && time < lesson.Lesson.LikelyEnd)],
        };
    }

    /// <summary>Each date that has lessons or exams, in order.</summary>
    public static IEnumerable<DaySchedule> CreateAll(LessonSelection selection, AcademicCalendar calendar)
    {
        var teachingDates = selection.TeachingPeriods.SelectMany(period => period.Dates());
        var otherDates = selection.FindDated(date: null)
            .Select(lesson => lesson.Lesson.Date!.Value);
        return teachingDates.Concat(otherDates)
            .Distinct()
            .Order()
            .Select(date => Create(
                selection,
                date,
                calendar))
            .Where(day => !day.Lessons.IsEmpty);
    }

    public static DaySchedule Create(
        LessonSelection selection,
        DateOnly date,
        AcademicCalendar calendar)
    {
        bool Includes(ImmutableArray<SemesterDateRange> periods)
        {
            return periods.Any(period => period.Contains(date));
        }

        bool IsTaught(IndexedLesson lesson) => Includes(selection.TeachingPeriodsOf(lesson));

        DayStatus FindStatus()
        {
            bool isHoliday = calendar.IsHoliday(date);
            if (Includes(selection.TeachingPeriods) && !isHoliday)
            {
                return DayStatus.Teaching;
            }

            // The session goes on during the winter holidays.
            if (Includes(selection.ExamPeriods))
            {
                return DayStatus.ExamSession;
            }
            if (isHoliday)
            {
                return DayStatus.Holiday;
            }
            return DayStatus.OutsideSemester;
        }

        // Lessons with their own dates don't follow the parity of the week.
        bool followsParity = selection.FindWeekly(day: null)
            .Any(IsTaught);
        var weekly = selection.FindWeekly(date.DayOfWeek)
            .Where(IsTaught)
            .Where(lesson => calendar.HasLesson(lesson.Lesson, date));
        return new()
        {
            Date = date,
            Status = FindStatus(),
            WeekParity = followsParity
                ? calendar.FindParity(date)
                : null,
            Lessons =
            [
                .. weekly.Concat(selection.FindDated(date))
                    .OrderBy(lesson => lesson.Lesson.Start),
            ],
        };
    }
}
