using FmiScheduleUpdates;
using FmiWebsiteInterop;
using ScheduleLib.Dates;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Tests;

public sealed class SourceSelectionTests
{
    private static readonly FmiTeachingDates Autumn = new(new(2026, 9, 1), new(2026, 12, 14));
    private static readonly FmiTeachingDates Spring = new(new(2027, 2, 1), new(2027, 5, 1));
    private static readonly FmiTeachingDates SpringOfThirdYear = new(new(2027, 2, 22), new(2027, 4, 11));

    private static SourceSelection Select(DateOnly today, params FmiTeachingDates?[] dates)
    {
        var downloads = dates.Select((range, index) => new FmiScheduleDownload(
                new(
                    index + 1,
                    new($"https://fmi.usm.md/orar{index + 1}.pdf"),
                    UploadDate: null)
                {
                    TeachingDates = range,
                },
                [(byte) index]))
            .ToArray();
        return SourceSelection.Select(downloads, today);
    }

    private static IEnumerable<int> YearsOf(SourceSelection selection)
    {
        return selection.Downloads.Select(download => download.Link.Year);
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
    public void OneYearCanBeImportedAlone()
    {
        var downloads = FakeWebsite.Download(FakeWebsite.FirstVersion)
            .Where(download => download.Link.Year == 3)
            .ToArray();
        var selection = SourceSelection.Select(downloads, new(2026, 10, 1));

        var imported = FmiScheduleImporter.Import(
            new(
                selection.PeriodStart,
                selection.Downloads,
                selection.Sources),
            strict: false,
            CancellationToken.None);
        var timetable = TimetableProjection.Create(imported, selection.Term);

        Assert.All(timetable.Groups, group => Assert.Equal(expected: 3, actual: group.Grade));
        Assert.Equal(
            expected: ImportedFixture.FirstProjection.Groups.Where(group => group.Grade == 3)
                .Select(group => group.Name),
            actual: timetable.Groups.Select(group => group.Name));
    }
}
