using System.Globalization;
using FmiWebsiteInterop;
using ScheduleLib.Dates;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Tests;

public sealed class SourceSelectionTests
{
    private static readonly FmiDateRange Autumn = new(new(2026, 9, 1), new(2026, 12, 14));
    private static readonly FmiDateRange Spring = new(new(2027, 2, 1), new(2027, 5, 1));
    private static readonly FmiDateRange SpringOfThirdYear = new(new(2027, 2, 22), new(2027, 4, 11));

    private static readonly FmiDateRange AutumnExams = new(new(2026, 12, 15), new(2027, 1, 31));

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
            new(2026, 10, 1),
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
            new(2026, 12, 10),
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
            new(2026, 12, 15),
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
        var selection = Select(
            new(2026, 10, 1),
            Autumn,
            Autumn,
            new(new(2025, 9, 1), new(2025, 12, 14)));

        Assert.Equal(expected: [1, 2], actual: YearsOf(selection));
        Assert.Empty(selection.LessonsOfOtherSemester);
    }

    [Fact]
    public void AnEndedSemesterStaysUntilThereIsAnother()
    {
        var selection = Select(
            new(2027, 1, 20),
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

        var duringExams = SourceSelection.Select(page, new(2027, 1, 31));
        var afterExams = SourceSelection.Select(page, new(2027, 2, 1));

        Assert.Equal(expected: new Term(2026, Semester.Sem1), actual: duringExams.Term);
        Assert.Equal(expected: new Term(2026, Semester.Sem2), actual: afterExams.Term);
    }

    [Theory]
    [InlineData("2027-01-04")]
    [InlineData("2027-02-08")]
    public void ExamsAfterTheNewYearBelongToTheAutumnSemester(string start)
    {
        var examStart = DateOnly.Parse(start, CultureInfo.InvariantCulture);
        var page = new FmiSchedulePage
        {
            Lessons = CreatePage(Autumn, Autumn, Spring).Lessons,
            PartTimeLessons = [],
            Exams = [CreateTimetable("exams.pdf", new(examStart, examStart.AddDays(20)))],
        };

        var selection = SourceSelection.Select(page, examStart.AddDays(10));

        Assert.Equal(expected: new Term(2026, Semester.Sem1), actual: selection.Term);
    }

    [Fact]
    public void TimetablesOfAnotherStudyYearAreLeftOut()
    {
        var thisYear = CreateTimetable("fr1", new(new(2026, 10, 26), new(2026, 11, 22)));
        var nextSemester = CreateTimetable("fr2", Spring);
        var withoutDates = CreateTimetable("fr3", dates: null);
        var lastYear = CreateTimetable("fr4", new(new(2026, 2, 2), new(2026, 3, 1)));
        var page = new FmiSchedulePage
        {
            Lessons = CreatePage(Autumn, Autumn, Autumn).Lessons,
            PartTimeLessons = [thisYear, nextSemester, withoutDates, lastYear],
            Exams = [lastYear, thisYear],
        };

        var selection = SourceSelection.Select(page, new(2026, 10, 1));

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

        var selection = SourceSelection.Select(page, new(2026, 10, 1));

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
