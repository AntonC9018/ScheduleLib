namespace ScheduleService.Timetables;

internal static class WeekDays
{
    public const int Count = 7;

    public static int FromMonday(this DayOfWeek day)
    {
        int shifted = (int) day + Count - (int) DayOfWeek.Monday;
        return shifted % Count;
    }
}
