using ScheduleLib.Dates;

namespace ScheduleService.Timetables;

public enum PeriodKind
{
    DayTeaching,
    PartTimeTeaching,
    DayExams,
}

/// <summary>The dates that the website prints for a timetable.</summary>
/// <param name="Kind">What takes place in the period, and for whom.</param>
/// <param name="Grade">The study year of the students.</param>
/// <param name="Dates">The printed dates.</param>
public sealed record PublishedPeriod(
    PeriodKind Kind,
    int Grade,
    SemesterDateRange Dates);
