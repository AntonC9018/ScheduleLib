using System.Collections.Immutable;
using FmiWebsiteInterop;
using ScheduleLib.Dates;
using ScheduleService.Timetables;

namespace ScheduleService.Updates;

/// <summary>
/// The published files that belong to one semester. The faculty replaces the file of each year at its
/// own time, so for a while the website can have files of two semesters.
/// </summary>
public sealed record SourceSelection
{
    /// <summary>The semester that isn't over yet, or else the last one.</summary>
    public required Term Term { get; init; }

    /// <summary>The first teaching day of the semester.</summary>
    public required DateOnly PeriodStart { get; init; }

    public required ImmutableArray<FmiScheduleLink> Lessons { get; init; }

    /// <summary>
    /// The weekly timetables of the other semester of the study year. Their groups have the same exams
    /// as if their timetable was of this semester.
    /// </summary>
    public required ImmutableArray<FmiScheduleLink> LessonsOfOtherSemester { get; init; }

    /// <summary>
    /// The timetables with dates, of the whole study year. Those of the other semester are true as
    /// long as they are published.
    /// </summary>
    public required ImmutableArray<FmiTimetableLink> PartTimeLessons { get; init; }

    /// <inheritdoc cref="PartTimeLessons"/>
    public required ImmutableArray<FmiTimetableLink> Exams { get; init; }

    public ImmutableArray<PublishedPeriod> Periods
    {
        get
        {
            return
            [
                .. Lessons.SelectMany(link => Describe(
                    PeriodKind.DayTeaching,
                    [link.Year],
                    link.TeachingDates)),
                .. PartTimeLessons.SelectMany(link => Describe(
                    PeriodKind.PartTimeTeaching,
                    link.Years,
                    link.Dates)),
                .. Exams.SelectMany(link => Describe(
                    PeriodKind.DayExams,
                    link.Years,
                    link.Dates)),
            ];

            static IEnumerable<PublishedPeriod> Describe(
                PeriodKind kind,
                ImmutableArray<int> grades,
                FmiDateRange? dates)
            {
                if (dates is not { } range)
                {
                    return [];
                }
                var period = new SemesterDateRange
                {
                    Start = range.Start,
                    EndInclusive = range.EndInclusive,
                };
                return grades.Select(grade => new PublishedPeriod(
                    kind,
                    grade,
                    period));
            }
        }
    }

    public static SourceSelection Select(FmiSchedulePage page, DateOnly today)
    {
        var selected = SelectTerm(page, today);

        bool IsInSelectedTerm(FmiDateRange? dates)
        {
            if (dates is not { } range)
            {
                return true;
            }
            if (Term.Of(range.Start) != selected.Term)
            {
                return false;
            }
            return true;
        }

        bool IsInSelectedYear(FmiDateRange? dates)
        {
            if (dates is not { } range)
            {
                return true;
            }
            if (!selected.Term.IsInStudyYear(range.Start))
            {
                return false;
            }
            return true;
        }

        return new()
        {
            Term = selected.Term,
            PeriodStart = selected.Start,
            Lessons = [.. page.Lessons.Where(link => IsInSelectedTerm(link.TeachingDates))],
            LessonsOfOtherSemester =
            [
                .. page.Lessons.Where(link => !IsInSelectedTerm(link.TeachingDates))
                    .Where(link => IsInSelectedYear(link.TeachingDates)),
            ],
            PartTimeLessons = [.. page.PartTimeLessons.Where(link => IsInSelectedYear(link.Dates))],
            Exams = [.. page.Exams.Where(link => IsInSelectedYear(link.Dates))],
        };
    }

    private static PublishedTerm SelectTerm(FmiSchedulePage page, DateOnly today)
    {
        var examDates = page.Exams.Select(link => link.Dates)
            .OfType<FmiDateRange>()
            .ToLookup(
                keySelector: dates => Term.OfExams(dates.Start),
                elementSelector: dates => dates);
        var terms = page.Lessons.Select(link => link.TeachingDates)
            .OfType<FmiDateRange>()
            .GroupBy(dates => Term.Of(dates.Start))
            .Select(teaching => PublishedTerm.Of(teaching, exams: examDates[teaching.Key]))
            .OrderBy(term => term.Start)
            .ToArray();
        if (terms.Length == 0)
        {
            var assumedTerm = Term.Of(today);
            return new(
                assumedTerm,
                Start: assumedTerm.GetUsualStart(),
                EndInclusive: today);
        }
        return terms.FirstOrDefault(
            term => term.EndInclusive >= today,
            defaultValue: terms[^1]);
    }

    private readonly record struct PublishedTerm(
        Term Term,
        DateOnly Start,
        DateOnly EndInclusive)
    {
        public static PublishedTerm Of(IGrouping<Term, FmiDateRange> teaching, IEnumerable<FmiDateRange> exams)
        {
            var start = teaching.Min(range => range.Start);
            var end = teaching.Concat(exams)
                .Max(range => range.EndInclusive);
            return new(
                teaching.Key,
                Start: start,
                EndInclusive: end);
        }
    }
}
