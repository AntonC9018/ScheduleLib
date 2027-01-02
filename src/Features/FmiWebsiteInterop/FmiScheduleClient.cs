using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace FmiWebsiteInterop;

/// <summary>The teaching weeks that the website prints for a schedule.</summary>
public readonly record struct FmiTeachingDates(DateOnly Start, DateOnly EndInclusive);

public sealed record FmiScheduleLink(int Year, Uri Url, DateOnly? UploadDate)
{
    /// <summary>Null when the link text isn't a valid date range.</summary>
    public FmiTeachingDates? TeachingDates { get; init; }
}

public sealed record FmiScheduleDownload(FmiScheduleLink Link, byte[] Content);

public sealed class FmiScheduleClient(HttpClient http)
{
    public static readonly Uri SchedulePage = new("https://fmi.usm.md/orar/");

    public async Task<IReadOnlyList<FmiScheduleDownload>> DownloadAsync(CancellationToken cancellationToken = default)
    {
        var html = await http.GetStringAsync(SchedulePage, cancellationToken);
        var links = Discover(html, SchedulePage);
        var downloads = new List<FmiScheduleDownload>();
        foreach (var link in links)
        {
            var bytes = await http.GetByteArrayAsync(link.Url, cancellationToken);
            if (!bytes.AsSpan()
                    .StartsWith("%PDF-"u8))
            {
                throw new FmiScheduleLinkDidNotReturnPdfException(link.Url);
            }

            downloads.Add(new FmiScheduleDownload(link, bytes));
        }
        return downloads;
    }

    public static IReadOnlyList<FmiScheduleLink> Discover(string html, Uri page)
    {
        using var document = new HtmlParser().ParseDocument(html);
        var prefix = new StringBuilder();
        var links = new Dictionary<int, FmiScheduleLink>();
        Visit(document.Body ?? throw new FormatException("Schedule page has no body."));
        if (!links.Keys.Order()
                .SequenceEqual(new[]
                {
                    1,
                    2,
                    3,
                }))
        {
            throw new FormatException("Expected exactly the three regular bachelor schedule PDFs.");
        }

        return links.Values.OrderBy(l => l.Year)
            .ToArray();

        void Visit(INode node)
        {
            if (node is IText text)
            {
                prefix.Append(text.Data);
                return;
            }
            if (node is IElement element)
            {
                if (element.LocalName is "script" or "style")
                {
                    return;
                }

                if (element.LocalName == "br")
                {
                    prefix.Append(' ');
                }

                if (element.LocalName == "a")
                {
                    TryAddLink(element);
                }
            }

            foreach (var child in node.ChildNodes)
            {
                Visit(child);
            }
        }

        void TryAddLink(IElement element)
        {
            if (element.GetAttribute("href") is not { } href)
            {
                return;
            }

            if (!Uri.TryCreate(
                    baseUri: page,
                    href,
                    result: out var uri))
            {
                return;
            }

            if (!uri.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var match = Regex.Match(
                input: prefix.ToString(),
                pattern: @"Anul\s+(III|II|I)\s+Licen[ţț][ăa]:?\s*$");
            if (!match.Success)
            {
                return;
            }

            var year = match.Groups[1].Value.Length;
            FmiScheduleLink link = new(
                year,
                uri,
                ReadUploadDate(element))
            {
                TeachingDates = ReadTeachingDates(element),
            };
            if (!links.TryAdd(year, link))
            {
                throw new AmbiguousFmiScheduleLinksException(year);
            }
        }
    }

    private static FmiTeachingDates? ReadTeachingDates(IElement link)
    {
        var match = Regex.Match(
            input: link.TextContent,
            pattern: @"^\s*(\d{2}\.\d{2}\.\d{4})\s*[-–—]\s*(\d{2}\.\d{2}\.\d{4})\s*$");
        if (!match.Success)
        {
            return null;
        }

        if (ParseDate(match.Groups[1].Value) is not { } start)
        {
            return null;
        }
        if (ParseDate(match.Groups[2].Value) is not { } end)
        {
            return null;
        }
        if (end < start)
        {
            return null;
        }
        return new(start, end);

        static DateOnly? ParseDate(string text)
        {
            if (!DateOnly.TryParseExact(
                    text,
                    "dd.MM.yyyy",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date))
            {
                return null;
            }
            return date;
        }
    }

    private static DateOnly? ReadUploadDate(IElement link)
    {
        // Only metadata explicitly attached to this schedule. Semester ranges,
        // WordPress page dates, URL directories and PDF creation dates are not upload dates.
        var value = link.GetAttribute("data-upload-date")
            ?? link.QuerySelector("time[datetime]")
                ?.GetAttribute("datetime");
        if (value is null)
        {
            var labelled = Regex.Match(
                input: link.GetAttribute("title") ?? link.TextContent,
                pattern:
                @"(?i)(?:uploaded|încărcat[ă]?|actualizat[ă]?)\s*:?\s*(\d{4}-\d{2}-\d{2}|\d{2}\.\d{2}\.\d{4})");
            if (labelled.Success)
            {
                value = labelled.Groups[1].Value;
            }
        }
        if (value is null)
        {
            return null;
        }

        var datePart = value.Split('T')[0];
        if (!DateOnly.TryParseExact(
                datePart,
                ["yyyy-MM-dd", "dd.MM.yyyy"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            throw new InvalidFmiScheduleUploadDateException(value);
        }

        return date;
    }
}
