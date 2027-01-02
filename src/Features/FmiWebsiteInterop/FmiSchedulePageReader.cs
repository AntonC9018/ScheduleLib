using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace FmiWebsiteInterop;

internal enum FmiPageSection
{
    Lessons,
    Exams,
    Other,
}

internal enum FmiProgramme
{
    DayBachelor,
    PartTimeBachelor,
    Other,
}

/// <summary>A link to a timetable with what the headings and the label before it say about it.</summary>
internal sealed record FmiPageLink(
    FmiPageSection Section,
    FmiProgramme Programme,
    ImmutableArray<int> Years,
    Uri Url,
    IElement Element);

/// <summary>
/// Reads the page from top to bottom. A heading names the kind of timetable or the programme of what
/// follows it, and a label such as "Anul II Licență:" names the years of the links after it.
/// </summary>
internal sealed partial class FmiSchedulePageReader(Uri page)
{
    private const string GoogleSheets = "docs.google.com";

    private readonly ImmutableArray<FmiPageLink>.Builder _links = ImmutableArray.CreateBuilder<FmiPageLink>();
    private readonly StringBuilder _textBeforeLink = new();
    private FmiPageSection _section = FmiPageSection.Lessons;
    private FmiProgramme _programme = FmiProgramme.DayBachelor;
    private ImmutableArray<int> _years = [];

    public ImmutableArray<FmiPageLink> Read(IHtmlElement body)
    {
        Visit(body);
        return _links.DrainToImmutable();
    }

    private void Visit(INode node)
    {
        switch (node)
        {
            case IText text:
            {
                _textBeforeLink.Append(text.Data);
                return;
            }
            case IElement { LocalName: "script" or "style" }:
            {
                return;
            }
            case IElement { LocalName: "br" }:
            {
                _textBeforeLink.Append(' ');
                return;
            }
            case IHtmlHeadingElement heading:
            {
                if (TryEnterHeading(heading))
                {
                    return;
                }
                break;
            }
            case IHtmlAnchorElement link:
            {
                AddLink(link);
                return;
            }
        }

        foreach (var child in node.ChildNodes)
        {
            Visit(child);
        }
    }

    private bool TryEnterHeading(IHtmlHeadingElement heading)
    {
        var title = heading.TextContent.Trim();
        if (title.StartsWith("Orarul", StringComparison.OrdinalIgnoreCase))
        {
            _section = SectionOf(title);
            _programme = FmiProgramme.DayBachelor;
        }
        else if (title.StartsWith("Ciclul", StringComparison.OrdinalIgnoreCase))
        {
            _programme = ProgrammeOf(title);
        }
        else
        {
            return false;
        }

        _years = [];
        _textBeforeLink.Clear();
        return true;
    }

    private static FmiPageSection SectionOf(string title)
    {
        if (LessonsTitle.IsMatch(title))
        {
            return FmiPageSection.Lessons;
        }
        if (title.Contains("sesiunii ordinare", StringComparison.OrdinalIgnoreCase))
        {
            return FmiPageSection.Exams;
        }
        return FmiPageSection.Other;
    }

    private static FmiProgramme ProgrammeOf(string title)
    {
        if (!BachelorTitle.IsMatch(title))
        {
            return FmiProgramme.Other;
        }
        if (PartTimeTitle.IsMatch(title))
        {
            return FmiProgramme.PartTimeBachelor;
        }
        return FmiProgramme.DayBachelor;
    }

    private void AddLink(IHtmlAnchorElement element)
    {
        var textBefore = _textBeforeLink.ToString();
        _textBeforeLink.Clear();
        var isLabelled = false;
        if (YearsLabel.Matches(textBefore) is [.., var label])
        {
            _years = ReadYears(label);
            isLabelled = string.IsNullOrWhiteSpace(textBefore[(label.Index + label.Length)..]);
        }

        // Other links, such as to the rules of a course, can stand between the timetables.
        if (!isLabelled && !FmiSchedulePage.DateRange.IsMatch(element.TextContent))
        {
            return;
        }
        if (_years.IsEmpty)
        {
            return;
        }
        if (element.GetAttribute("href") is not { } href)
        {
            return;
        }
        if (!Uri.TryCreate(baseUri: page, relativeUri: href, result: out var url))
        {
            return;
        }
        var file = AddressOfFile(url);
        _links.Add(new(
            _section,
            _programme,
            _years,
            file,
            element));
    }

    /// <summary>Empty for the years of another programme.</summary>
    private ImmutableArray<int> ReadYears(Match label)
    {
        if (label.Groups["master"].Success)
        {
            return [];
        }
        if (_programme == FmiProgramme.DayBachelor)
        {
            if (!label.Groups["bachelor"].Success)
            {
                return [];
            }
        }

        return
        [
            .. YearRange.Matches(label.Groups["years"].Value)
                .SelectMany(ReadRange)
                .Distinct()
                .Order(),
        ];

        static IEnumerable<int> ReadRange(Match range)
        {
            var first = ReadYear(range.Groups["first"]);
            var last = range.Groups["last"] is { Success: true } group
                ? ReadYear(group)
                : first;
            int count = last - first + 1;
            return Enumerable.Range(start: first, count: Math.Max(val1: count, val2: 0));
        }

        static int ReadYear(Group year)
        {
            return year.Value switch
            {
                "I" => 1,
                "II" => 2,
                "III" => 3,
                "IV" => 4,
                _ => throw new UnexpectedFmiStudyYearException(year.Value),
            };
        }
    }

    /// <summary>A link to a Google sheet opens its editor.</summary>
    private static Uri AddressOfFile(Uri url)
    {
        if (url.Host != GoogleSheets)
        {
            return url;
        }
        if (SheetPath.Match(url.AbsolutePath) is not { Success: true } sheet)
        {
            return url;
        }
        return new($"https://{GoogleSheets}{sheet.Value}/export?format=xlsx");
    }

    [GeneratedRegex(@"^Orarul\s+lec[ţț]iilor", RegexOptions.IgnoreCase)]
    private static partial Regex LessonsTitle { get; }

    [GeneratedRegex(@"^Ciclul\s+I\b", RegexOptions.IgnoreCase)]
    private static partial Regex BachelorTitle { get; }

    [GeneratedRegex(@"\bFR\b|frecven[ţț][ăa]\s+redus[ăa]", RegexOptions.IgnoreCase)]
    private static partial Regex PartTimeTitle { get; }

    [GeneratedRegex(
        @"\bAn(?:ul|ii)\s+(?<years>(?:III|II|IV|I)\b(?:\s*[-–—,]\s*(?:III|II|IV|I)\b)*)"
        + @"\s*(?:(?<bachelor>Licen[ţț][ăa])|(?<master>Master\w*))?\s*:?")]
    private static partial Regex YearsLabel { get; }

    [GeneratedRegex(@"(?<first>[IV]+)(?:\s*[-–—]\s*(?<last>[IV]+))?")]
    private static partial Regex YearRange { get; }

    [GeneratedRegex("^/spreadsheets/d/[^/]+")]
    private static partial Regex SheetPath { get; }
}
