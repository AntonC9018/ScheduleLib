using FmiWebsiteInterop;

namespace ParsePdf.Tests;

public sealed class FmiSchedulePageTests
{
    private static readonly DateOnly FirstDayOfFall = new(year: 2026, month: 9, day: 1);
    private static readonly DateOnly LastDayOfFall = new(year: 2026, month: 12, day: 14);
    private static readonly DateOnly FirstDayOfSpring = new(year: 2027, month: 2, day: 1);
    private static readonly DateOnly LastDayOfSpring = new(year: 2027, month: 5, day: 1);
    private static readonly FmiDateRange Fall = new(
        Start: FirstDayOfFall,
        EndInclusive: LastDayOfFall);
    private static readonly FmiDateRange Spring = new(
        Start: FirstDayOfSpring,
        EndInclusive: LastDayOfSpring);

    private static FmiSchedulePage Parse(string html) => FmiSchedulePage.Parse(html, FmiScheduleClient.SchedulePage);

    private static FmiSchedulePage ParsePublishedPage()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "fmi-schedule-page.html");
        return Parse(File.ReadAllText(path));
    }

    private static string Describe(FmiTimetableLink link)
    {
        return $"{string.Join(',', link.Years)} {link.Dates?.Start:dd.MM.yyyy}-{link.Dates?.EndInclusive:dd.MM.yyyy}";
    }

    [Fact]
    public void FindsTheLessonsOfDayStudentsOnThePublishedPage()
    {
        var page = ParsePublishedPage();

        Assert.Equal(
            expected: ["orar1.pdf", "orar2.pdf", "orar3.pdf"],
            actual: page.Lessons.Select(link => Path.GetFileName(link.Url.AbsolutePath)));
        Assert.All(page.Lessons, link => Assert.Equal(expected: Fall, actual: link.TeachingDates));
        Assert.All(page.Lessons, link => Assert.Null(link.UploadDate));
    }

    [Fact]
    public void FindsThePartTimeSheetsOnThePublishedPage()
    {
        var page = ParsePublishedPage();

        Assert.Equal(
            expected:
            [
                "1,3 26.10.2026-22.11.2026",
                "2,4 21.09.2026-18.10.2026",
                "2,4 23.11.2026-24.12.2026",
            ],
            actual: page.PartTimeLessons.Select(Describe));
        Assert.Equal(
            expected: "https://docs.google.com/spreadsheets/d/"
            + "14kRORVF-Op9isx6yIAFFS4giUawHqETTvukwBbcTLw4/export?format=xlsx",
            actual: page.PartTimeLessons[0].Url.AbsoluteUri);
    }

    [Fact]
    public void FindsTheExamsButNotTheResitsOnThePublishedPage()
    {
        var exams = Assert.Single(ParsePublishedPage().Exams);

        Assert.Equal(expected: "1,2,3 15.12.2026-31.01.2027", actual: Describe(exams));
        Assert.EndsWith(expectedEndString: "/orar_sesiune_iarna_26_27.pdf", actualString: exams.Url.AbsolutePath);
    }

    [Fact]
    public void ReadsRelativeLinksAndExplicitUploadDates()
    {
        var page = Parse(
            """
            <p>Anul I Licenţă: <a href="/one.pdf" data-upload-date="2026-09-17">01.09.2026 - 14.12.2026</a></p>
            <p>Anul II Licență: <a href="/two.pdf"><time datetime="2026-09-18T10:00:00">upload</time></a></p>
            <p>Anul III Licenţă: <a href="/notes.docx">01.09.2026 - 14.12.2026</a></p>
            <p>Anul III Licenţă: <a href="/three.pdf">01.09.2026 - 14.12.2026</a></p>
            Examene: <a href="/exams.pdf">exams</a>
            """);

        Assert.Equal(expected: new("https://fmi.usm.md/one.pdf"), actual: page.Lessons[0].Url);
        Assert.Equal(
            expected: [new DateOnly(year: 2026, month: 9, day: 17), new DateOnly(year: 2026, month: 9, day: 18), null],
            actual: page.Lessons.Select(link => link.UploadDate));
        Assert.Empty(page.Exams);
    }

    [Fact]
    public void ReadsTeachingDatesFromTheLinkText()
    {
        var page = Parse(
            """
            <p>Anul I Licenţă: <a href="/one.pdf"><strong>1.9.26 &#8211; 14.12.2026</strong></a></p>
            <p>Anul II Licență: <a href="/two.pdf">14.12.2026 - 01.09.2026</a></p>
            <p>Anul III Licenţă: <a href="/three.pdf">01.02.2027 - 01.05.2027</a></p>
            """);

        Assert.Equal(
            expected: [Fall, null, Spring],
            actual: page.Lessons.Select(link => link.TeachingDates));
    }

    [Fact]
    public void RejectsMissingSchedules()
    {
        var exception = Assert.Throws<UnexpectedFmiScheduleYearsException>(() =>
            Parse("Anul I Licenţă: <a href='/one.pdf'>one</a>"));

        Assert.Equal<int>(expected: [1], actual: exception.Years);
    }

    [Fact]
    public void RejectsAmbiguousSchedules()
    {
        var exception = Assert.Throws<AmbiguousFmiScheduleLinksException>(() =>
            Parse("Anul I Licenţă: <a href='/one.pdf'>one</a> Anul I Licenţă: <a href='/two.pdf'>two</a>"));

        Assert.Equal(expected: 1, actual: exception.Year);
    }
}
