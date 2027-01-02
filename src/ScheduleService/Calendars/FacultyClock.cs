using ScheduleService.Timetables;

namespace ScheduleService.Calendars;

/// <summary>The wall clock of the faculty, wherever the service runs.</summary>
public sealed class FacultyClock(TimeProvider time)
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Chisinau");

    public DateTime Now
    {
        get
        {
            var local = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone);
            return local.DateTime;
        }
    }

    public DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>The next such day, today included.</summary>
    public DateOnly Next(DayOfWeek day)
    {
        var today = Today;
        int daysAhead = (day - today.DayOfWeek + WeekDays.Count) % WeekDays.Count;
        return today.AddDays(daysAhead);
    }
}
