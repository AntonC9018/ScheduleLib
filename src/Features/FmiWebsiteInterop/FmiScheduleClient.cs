namespace FmiWebsiteInterop;

public sealed record FmiScheduleDownload(FmiScheduleLink Link, byte[] Content);

public sealed class FmiScheduleClient(HttpClient http)
{
    public static readonly Uri SchedulePage = new("https://fmi.usm.md/orar/");

    public async Task<FmiSchedulePage> ReadPageAsync(CancellationToken cancellationToken = default)
    {
        var html = await http.GetStringAsync(SchedulePage, cancellationToken);
        return FmiSchedulePage.Parse(html, SchedulePage);
    }

    public async Task<IReadOnlyList<FmiScheduleDownload>> DownloadAsync(CancellationToken cancellationToken = default)
    {
        var page = await ReadPageAsync(cancellationToken);
        return await DownloadLessonsAsync(page.Lessons, cancellationToken);
    }

    public async Task<IReadOnlyList<FmiScheduleDownload>> DownloadLessonsAsync(
        IEnumerable<FmiScheduleLink> links,
        CancellationToken cancellationToken = default)
    {
        var downloads = new List<FmiScheduleDownload>();
        foreach (var link in links)
        {
            var content = await DownloadPdfAsync(link.Url, cancellationToken);
            downloads.Add(new(link, content));
        }
        return downloads;
    }

    public Task<byte[]> DownloadPdfAsync(Uri url, CancellationToken cancellationToken = default)
    {
        return DownloadFileAsync(
            url,
            FmiFileFormat.Pdf,
            cancellationToken);
    }

    public Task<byte[]> DownloadWorkbookAsync(Uri url, CancellationToken cancellationToken = default)
    {
        return DownloadFileAsync(
            url,
            FmiFileFormat.Workbook,
            cancellationToken);
    }

    private async Task<byte[]> DownloadFileAsync(
        Uri url,
        FmiFileFormat format,
        CancellationToken cancellationToken)
    {
        var content = await http.GetByteArrayAsync(url, cancellationToken);
        var signature = format switch
        {
            FmiFileFormat.Pdf => "%PDF-"u8,
            FmiFileFormat.Workbook => "PK"u8,
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
        if (!content.AsSpan()
                .StartsWith(signature))
        {
            throw new UnexpectedFmiFileException(url, format);
        }
        return content;
    }
}
