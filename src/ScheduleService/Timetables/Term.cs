using ScheduleLib.Dates;

namespace ScheduleService.Timetables;

/// <param name="StudyYear">The calendar year in which the study year starts.</param>
/// <param name="Semester">The half of the study year.</param>
public sealed record Term(int StudyYear, Semester Semester)
{
    private const int FirstMonthOfStudyYear = 8;
    private const int LastMonthOfAutumnExams = 2;

    public static Term Of(DateOnly date)
    {
        if (date.Month >= FirstMonthOfStudyYear)
        {
            return new(date.Year, Semester.Sem1);
        }
        return new(date.Year - 1, Semester.Sem2);
    }

    /// <summary>The semester that an exam session ends.</summary>
    public static Term OfExams(DateOnly start)
    {
        if (start.Month <= LastMonthOfAutumnExams)
        {
            return new(start.Year - 1, Semester.Sem1);
        }
        return Of(start);
    }

    /// <summary>The usual first teaching day, for when nothing states the actual one.</summary>
    public DateOnly GetUsualStart()
    {
        if (Semester == Semester.Sem1)
        {
            return new(
                year: StudyYear,
                month: 9,
                day: 1);
        }
        return new(
            year: StudyYear + 1,
            month: 2,
            day: 1);
    }

    public bool IsInStudyYear(DateOnly date) => Of(date).StudyYear == StudyYear;
}
