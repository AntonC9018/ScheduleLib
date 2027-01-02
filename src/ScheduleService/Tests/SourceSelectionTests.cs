using System.Globalization;
using FmiWebsiteInterop;
using ScheduleLib.Dates;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Tests;

public sealed class SourceSelectionTests
{
    private static readonly FmiDateRange Autumn = Dates(first: "2026-09-01", last: "2026-12-14");
    private static readonly FmiDateRange Spring = Dates(first: "2027-02-01", last: "2027-05-01");
    private static readonly FmiDateRange SpringOfThirdYear = Dates(first: "2027-02-22", last: "2027-04-11");

    private static readonly FmiDateRange AutumnExams = Dates(first: "2026-12-15", last: "2027-01-31");

    private static FmiDateRange Dates(string first, string last)
    {
        var start = DateOnly.Parse(first, CultureInfo.InvariantCulture);
        var end = DateOnly.Parse(last, CultureInfo.InvariantCulture);
        return new(Start: start, EndInclusive: end);
    }

    private static SourceSelection Select(DateOnly today, params FmiDateRange?[] dates)
    {
        return SourceSelection.Select(CreatePage(dates), today);
    }

    private static FmiSchedulePage CreatePage(params FmiDateRange?[] teachingDates)
    {
        return new()
        {
            Lessons = [.. teachingDates.Select(CreateLink)],
            PartTimeLessons = [],
            Exams = [],
        };

        static FmiScheduleLink CreateLink(FmiDateRange? dates, int index)
        {
            int year = index + 1;
            return new(
                year,
                new($"https://fmi.usm.md/orar{year}.pdf"),
                UploadDate: null)
            {
                TeachingDates = dates,
            };
        }
    }

    private static FmiTimetableLink CreateTimetable(string name, FmiDateRange? dates)
    {
        return new(
            Years: [1, 3],
            new($"https://fmi.usm.md/{name}"),
            dates);
    }

    private static IEnumerable<int> YearsOf(SourceSelection selection)
    {
        return selection.Lessons.Select(link => link.Year);
    }

    [Fact]
    public void OneSemesterIsTakenWhole()
    {
        var selection = Select(
            new(year: 2026, month: 10, day: 1),
            Autumn,
            Autumn,
            Autumn);

        Assert.Equal(expected: new Term(2026, Semester.Sem1), actual: selection.Term);
        Assert.Equal(expected: Autumn.Start, actual: selection.PeriodStart);
        Assert.Equal(expected: [1, 2, 3], actual: YearsOf(selection));
    }

    [Fact]
    public void TheSemesterThatIsStillTaughtWins()
    {
        var selection = Select(
            new(year: 2026, month: 12, day: 10),
            Spring,
            Autumn,
            Autumn);

        Assert.Equal(expected: new Term(2026, Semester.Sem1), actual: selection.Term);
        Assert.Equal(expected: [2, 3], actual: YearsOf(selection));
        Assert.Equal(expected: [1], actual: selection.LessonsOfOtherSemester.Select(link => link.Year));
    }

    [Fact]
    public void TheNextSemesterTakesOverWhenTheOldOneEnds()
    {
        var selection = Select(
            new(year: 2026, month: 12, day: 15),
            Spring,
            Autumn,
            SpringOfThirdYear);

        Assert.Equal(expected: new Term(2026, Semester.Sem2), actual: selection.Term);
        Assert.Equal(expected: Spring.Start, actual: selection.PeriodStart);
        Assert.Equal(expected: [1, 3], actual: YearsOf(selection));
    }

    [Fact]
    public void LessonsOfAnotherStudyYearAreLeftOut()
    {
        var today = new DateOnly(year: 2026, month: 10, day: 1);
        var autumnBefore = Dates(first: "2025-09-01", last: "2025-12-14");

        var selection = Select(
            today,
            Autumn,
            Autumn,
            autumnBefore);

        Assert.Equal(expected: [1, 2], actual: YearsOf(selection));
        Assert.Empty(selection.LessonsOfOtherSemester);
    }

    [Fact]
    public void AnEndedSemesterStaysUntilThereIsAnother()
    {
        var selection = Select(
            new(year: 2027, month: 1, day: 20),
            Autumn,
            Autumn,
            Autumn);

        Assert.Equal(expected: new Term(2026, Semester.Sem1), actual: selection.Term);
    }

    [Theory]
    [InlineData("2026-09-20", 2026, Semester.Sem1, "2026-09-01")]
    [InlineData("2027-03-20", 2026, Semester.Sem2, "2027-02-01")]
    public void WithoutDatesTheSemesterFollowsFromTheDay(
        string today,
        int studyYear,
        Semester semester,
        string start)
    {
        var selection = Select(
            DateOnly.Parse(today),
            null,
            null,
            null);

        Assert.Equal(expected: new Term(studyYear, semester), actual: selection.Term);
        Assert.Equal(expected: DateOnly.Parse(start), actual: selection.PeriodStart);
        Assert.Equal(expected: [1, 2, 3], actual: YearsOf(selection));
    }

    [Fact]
    public void ASemesterLastsUntilItsExamsAreOver()
    {
        var page = new FmiSchedulePage
        {
            Lessons = CreatePage(Autumn, Autumn, Spring).Lessons,
            PartTimeLessons = [],
            Exams = [CreateTimetable("exams.pdf", AutumnExams)],
        };

        var duringExams = SourceSelection.Select(page, new(year: 2027, month: 1, day: 31));
        var afterExams = SourceSelection.Select(page, new(year: 2027, month: 2, day: 1));

        Assert.Equal(expected: new Term(2026, Semester.Sem1), actual: duringExams.Term);
        Assert.Equal(expected: new Term(2026, Semester.Sem2), actual: afterExams.Term);
    }

    [Theory]
    [InlineData("2027-01-04")]
    [InlineData("2027-02-08")]
    public void ExamsAfterTheNewYearBelongToTheAutumnSemester(string start)
    {
        var examStart = DateOnly.Parse(start, CultureInfo.InvariantCulture);
        var dates = new FmiDateRange(Start: examStart, EndInclusive: examStart.AddDays(20));
        var page = new FmiSchedulePage
        {
            Lessons = CreatePage(Autumn, Autumn, Spring).Lessons,
            PartTimeLessons = [],
            Exams = [CreateTimetable("exams.pdf", dates)],
        };

        var selection = SourceSelection.Select(page, examStart.AddDays(10));

        Assert.Equal(expected: new Term(2026, Semester.Sem1), actual: selection.Term);
    }

    [Fact]
    public void TimetablesOfAnotherStudyYearAreLeftOut()
    {
        var inThisSemester = Dates(first: "2026-10-26", last: "2026-11-22");
        var thisYear = CreateTimetable("fr1", inThisSemester);
        var nextSemester = CreateTimetable("fr2", Spring);
        var withoutDates = CreateTimetable("fr3", dates: null);
        var inLastStudyYear = Dates(first: "2026-02-02", last: "2026-03-01");
        var lastYear = CreateTimetable("fr4", inLastStudyYear);
        var page = new FmiSchedulePage
        {
            Lessons = CreatePage(Autumn, Autumn, Autumn).Lessons,
            PartTimeLessons = [thisYear, nextSemester, withoutDates, lastYear],
            Exams = [lastYear, thisYear],
        };

        var selection = SourceSelection.Select(page, new(year: 2026, month: 10, day: 1));

        Assert.Equal<FmiTimetableLink>(
            expected: [thisYear, nextSemester, withoutDates],
            actual: selection.PartTimeLessons);
        Assert.Equal<FmiTimetableLink>(expected: [thisYear], actual: selection.Exams);
    }

    [Fact]
    public void ThePrintedDatesAreGivenForEachYear()
    {
        var page = new FmiSchedulePage
        {
            Lessons = CreatePage(Autumn, null, Autumn).Lessons,
            PartTimeLessons = [CreateTimetable("fr", dates: null)],
            Exams = [CreateTimetable("exams.pdf", AutumnExams)],
        };

        var selection = SourceSelection.Select(page, new(year: 2026, month: 10, day: 1));

        Assert.Equal<(PeriodKind, int, DateOnly, DateOnly)>(
            expected:
            [
                (PeriodKind.DayTeaching, 1, Autumn.Start, Autumn.EndInclusive),
                (PeriodKind.DayTeaching, 3, Autumn.Start, Autumn.EndInclusive),
                (PeriodKind.DayExams, 1, AutumnExams.Start, AutumnExams.EndInclusive),
                (PeriodKind.DayExams, 3, AutumnExams.Start, AutumnExams.EndInclusive),
            ],
            actual: selection.Periods.Select(period => (
                period.Kind,
                period.Grade,
                period.Dates.Start,
                period.Dates.EndInclusive)));
    }

    [Fact]
    public void OneYearCanBeImportedAlone()
    {
        var timetable = ImportedFixture.ProjectOnly(link => link.Year == 3);

        Assert.All(timetable.Groups, group => Assert.Equal(expected: 3, actual: group.Grade));
        Assert.Equal(
            expected: ImportedFixture.FirstProjection.Groups.Where(group => group.Grade == 3)
                .Select(group => group.Name),
            actual: timetable.Groups.Select(group => group.Name));
    }
}
