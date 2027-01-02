using System.Collections.Frozen;
using ScheduleLib.Dates;
using ScheduleLib.ScheduleDefaults;
using ScheduleService.Timetables;

namespace ScheduleService.Calendars;

/// <summary>The study weeks and holidays of the faculty.</summary>
public sealed class AcademicCalendar
{
    private readonly FrozenDictionary<DateOnly, StudyWeek> _weeks = Config.StudyWeeks.ToFrozenDictionary(week => week.MondayDate);
    private readonly ManualWeeklyScheduledDateProvider _dates = new(Config.StudyWeeks, Config.HolidayPeriods);

    public bool IsHoliday(DateOnly date) => _dates.IsHoliday(date);

    /// <summary>Null outside of the study weeks.</summary>
    public Parity? FindParity(DateOnly date)
    {
        int daysFromMonday = date.DayOfWeek.FromMonday();
        if (!_weeks.TryGetValue(date.AddDays(-daysFromMonday), out var week))
        {
            return null;
        }
        return week.IsOddWeek
            ? Parity.OddWeek
            : Parity.EvenWeek;
    }

    /// <summary>The dates on which a weekly lesson takes place.</summary>
    public IEnumerable<DateOnly> DatesOf(TimetableLesson lesson, SemesterDateRange range)
    {
        return _dates.Dates(new()
        {
            Parity = lesson.Parity,
            Day = lesson.Day,
            From = range.Start,
            To = range.EndInclusive.AddDays(1),
        });
    }
}
