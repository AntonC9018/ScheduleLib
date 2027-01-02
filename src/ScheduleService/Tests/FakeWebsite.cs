using System.Net;
using FmiWebsiteInterop;

namespace ScheduleService.Tests;

/// <summary>The faculty's website with one of two versions of its timetables.</summary>
internal sealed class FakeWebsite : HttpMessageHandler
{
    public const string FirstVersion = "first";
    public const string SecondVersion = "second";
    private static readonly string[] Years = ["I", "II", "III"];

    public bool IsDown { get; set; }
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
        return Task.FromResult(Answer(request.RequestUri!));
    }

    private HttpResponseMessage Answer(Uri url)
    {
        if (IsDown)
        {
            return new(HttpStatusCode.ServiceUnavailable);
        }
        if (url == FmiScheduleClient.SchedulePage)
        {
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(CreateHtml(TeachingDates)),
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
        return $"<html><body>{string.Concat(links)}</body></html>";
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
