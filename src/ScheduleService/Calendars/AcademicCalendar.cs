using System.Collections.Immutable;
using ScheduleLib.Dates;
using ScheduleLib.ScheduleDefaults;
using ScheduleService.Timetables;

namespace ScheduleService.Calendars;

/// <summary>The study weeks and holidays of the faculty.</summary>
public sealed class AcademicCalendar
{
    /// <summary>
    /// The configured weeks can end before the lessons do. Parity still alternates in the next ones,
    /// but not over a break between semesters.
    /// </summary>
    private const int MaxDaysFromConfiguredWeek = 21;

    private readonly ImmutableArray<StudyWeek> _weeks = [.. Config.StudyWeeks];
    private readonly ManualWeeklyScheduledDateProvider _dates = new(Config.StudyWeeks, Config.HolidayPeriods);

    public bool IsHoliday(DateOnly date) => _dates.IsHoliday(date);

    /// <summary>Null far from the study weeks.</summary>
    public Parity? FindParity(DateOnly date)
    {
        int daysFromMonday = date.DayOfWeek.FromMonday();
        var monday = date.AddDays(-daysFromMonday);
        var nearest = _weeks.MinBy(DistanceFrom);
        if (DistanceFrom(nearest) > MaxDaysFromConfiguredWeek)
        {
            return null;
        }

        int weeksBetween = DistanceFrom(nearest) / WeekDays.Count;
        bool isSameParity = weeksBetween % 2 == 0;
        return nearest.IsOddWeek == isSameParity
            ? Parity.OddWeek
            : Parity.EvenWeek;

        int DistanceFrom(StudyWeek week) => Math.Abs(monday.DayNumber - week.MondayDate.DayNumber);
    }

    /// <summary>Whether a weekly lesson takes place on a date of its teaching period.</summary>
    public bool HasLesson(TimetableLesson lesson, DateOnly date)
    {
        if (lesson.Day != date.DayOfWeek)
        {
            return false;
        }
        if (IsHoliday(date))
        {
            return false;
        }

        // Without a known parity, a lesson too many is better than a missing one.
        if (FindParity(date) is { } parity && !lesson.Parity!.Value.IsMatch(parity))
        {
            return false;
        }
        return true;
    }

    /// <summary>The dates on which a weekly lesson takes place.</summary>
    public IEnumerable<DateOnly> DatesOf(TimetableLesson lesson, SemesterDateRange range)
    {
        for (var date = range.Start; date <= range.EndInclusive; date = date.AddDays(1))
        {
            if (HasLesson(lesson, date))
            {
                yield return date;
            }
        }
    }
}
