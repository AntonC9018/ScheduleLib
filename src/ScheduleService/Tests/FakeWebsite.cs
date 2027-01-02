using System.Net;
using FmiWebsiteInterop;

namespace ScheduleService.Tests;

/// <summary>The faculty's website with one of two versions of its timetables.</summary>
internal sealed class FakeWebsite : HttpMessageHandler
{
    public const string FirstVersion = "first";
    public const string SecondVersion = "second";
    private static readonly string[] Years = ["I", "II", "III"];

    private const string DatedFiles = "/dated/";

    private const string DatedTimetables =
        $"""
        <h3>Ciclul I, Licență, FR</h3>
        <p>Anii I, III: <a href="{DatedFiles}26.10.26_an1-3.xlsx">26.10.2026 – 22.11.2026</a></p>
        <p>Anii II, IV: <a href="{DatedFiles}21.09.26_an2-4.xlsx">21.09.2026 – 18.10.2026</a>
        <a href="{DatedFiles}23.11.26_an2-4.xlsx">23.11.2026 – 24.12.2026</a></p>
        <h2>Orarul sesiunii ordinare</h2>
        <h3>Ciclul I, Licență</h3>
        <p>Anii I-III Licență: <a href="{DatedFiles}15.12.26_an1-3.pdf">15.12.2026 – 31.01.2027</a></p>
        """;

    public bool IsDown { get; set; }

    /// <summary>Whether it has the timetables of part-time groups and of the exams too.</summary>
    public bool HasDatedTimetables { get; init; }

    /// <summary>What it answers in place of the files of <see cref="HasDatedTimetables"/>.</summary>
    public byte[]? DatedContent { get; set; }
    public string Version { get; set; } = FirstVersion;
    public string[] TeachingDates { get; } = AutumnDates();

    private static string[] AutumnDates()
    {
        return [.. Years.Select(_ => "01.09.2026 – 14.12.2026")];
    }

    public static FmiSchedulePage ReadPage()
    {
        var html = CreateHtml(AutumnDates());
        return FmiSchedulePage.Parse(html, FmiScheduleClient.SchedulePage);
    }

    public static IReadOnlyList<FmiScheduleDownload> Download(string version, IEnumerable<FmiScheduleLink> links)
    {
        return [.. links.Select(link => new FmiScheduleDownload(link, ReadFile(version, link.Url)))];
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var answer = Answer(request.RequestUri!);
        return Task.FromResult(answer);
    }

    private HttpResponseMessage Answer(Uri url)
    {
        if (IsDown)
        {
            return new(HttpStatusCode.ServiceUnavailable);
        }
        if (url == FmiScheduleClient.SchedulePage)
        {
            var html = CreateHtml(TeachingDates);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(HasDatedTimetables
                    ? $"{html}{DatedTimetables}"
                    : html),
            };
        }
        if (url.LocalPath.StartsWith(DatedFiles, StringComparison.Ordinal))
        {
            return new(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(DatedContent ?? ReadFile("dated", url)),
            };
        }
        return new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(ReadFile(Version, url)),
        };
    }

    private static string CreateHtml(string[] teachingDates)
    {
        var links = Years.Select((year, index) =>
            $"<p>Anul {year} Licență: <a href=\"/files/orar{index + 1}.pdf\">{teachingDates[index]}</a></p>");
        string content = string.Concat(links);
        return $"<html><body>{content}</body></html>";
    }

    private static byte[] ReadFile(string version, Uri url)
    {
        var fileName = Path.GetFileName(url.LocalPath);
        return File.ReadAllBytes(
            Path.Combine(
                AppContext.BaseDirectory,
                "website",
                version,
                fileName));
    }
}
