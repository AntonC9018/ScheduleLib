using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;

namespace FmiWebsiteInterop;

/// <summary>The period that the website prints for a timetable.</summary>
public readonly record struct FmiDateRange(DateOnly Start, DateOnly EndInclusive);

/// <summary>The weekly timetable of one year of day students.</summary>
public sealed record FmiScheduleLink(int Year, Uri Url, DateOnly? UploadDate)
{
    /// <summary>Null when the link text isn't a valid date range.</summary>
    public FmiDateRange? TeachingDates { get; init; }
}

/// <summary>A timetable of dated lessons or exams.</summary>
/// <param name="Years">The study years that the file is published for, in order.</param>
/// <param name="Url">Where the file itself is.</param>
/// <param name="Dates">Null when the link text isn't a valid date range.</param>
public sealed record FmiTimetableLink(ImmutableArray<int> Years, Uri Url, FmiDateRange? Dates);

/// <summary>
/// The timetables of bachelor students that the schedule page links to. The ones of master students
/// and of the resit session aren't read.
/// </summary>
public sealed partial class FmiSchedulePage
{
    /// <summary>One for each of the three years.</summary>
    public required ImmutableArray<FmiScheduleLink> Lessons { get; init; }

    public required ImmutableArray<FmiTimetableLink> PartTimeLessons { get; init; }

    /// <summary>The exams of day students.</summary>
    public required ImmutableArray<FmiTimetableLink> Exams { get; init; }

    public static FmiSchedulePage Parse(string html, Uri page)
    {
        using var document = new HtmlParser().ParseDocument(html);
        var links = new FmiSchedulePageReader(page).Read(document.Body!);
        return new()
        {
            Lessons = SelectLessons(links),
            PartTimeLessons = SelectTimetables(
                links,
                FmiPageSection.Lessons,
                FmiProgramme.PartTimeBachelor),
            Exams = SelectTimetables(
                links,
                FmiPageSection.Exams,
                FmiProgramme.DayBachelor),
        };
    }

    private static ImmutableArray<FmiScheduleLink> SelectLessons(ImmutableArray<FmiPageLink> links)
    {
        static bool IsPdf(FmiPageLink link)
        {
            if (link.Url.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        var lessons = links
            .Where(link => link is { Section: FmiPageSection.Lessons, Programme: FmiProgramme.DayBachelor })
            .Where(IsPdf)
            .SelectMany(
                collectionSelector: link => link.Years,
                resultSelector: (link, year) => new FmiScheduleLink(year, link.Url, ReadUploadDate(link))
                {
                    TeachingDates = ReadDates(link),
                })
            .OrderBy(link => link.Year)
            .ToImmutableArray();
        var ambiguous = lessons.GroupBy(link => link.Year)
            .FirstOrDefault(sameYear => sameYear.Skip(1).Any());
        if (ambiguous is not null)
        {
            throw new AmbiguousFmiScheduleLinksException(ambiguous.Key);
        }

        var years = lessons.Select(link => link.Year)
            .ToImmutableArray();
        if (!years.SequenceEqual([1, 2, 3]))
        {
            throw new UnexpectedFmiScheduleYearsException(years);
        }
        return lessons;
    }

    private static ImmutableArray<FmiTimetableLink> SelectTimetables(
        ImmutableArray<FmiPageLink> links,
        FmiPageSection section,
        FmiProgramme programme)
    {
        return
        [
            .. links.Where(link => link.Section == section && link.Programme == programme)
                .GroupBy(link => (link.Url, Dates: ReadDates(link)))
                .Select(sameFile => new FmiTimetableLink(
                    YearsOf(sameFile),
                    sameFile.Key.Url,
                    sameFile.Key.Dates)),
        ];

        static ImmutableArray<int> YearsOf(IEnumerable<FmiPageLink> sameFile)
        {
            return
            [
                .. sameFile.SelectMany(link => link.Years)
                    .Distinct()
                    .Order(),
            ];
        }
    }

    private static FmiDateRange? ReadDates(FmiPageLink link)
    {
        var match = DateRange.Match(link.Element.TextContent);
        if (!match.Success)
        {
            return null;
        }
        if (ParseDate(match.Groups["start"].Value) is not { } start)
        {
            return null;
        }
        if (ParseDate(match.Groups["end"].Value) is not { } end)
        {
            return null;
        }
        if (end < start)
        {
            return null;
        }
        return new(Start: start, EndInclusive: end);
    }

    private static DateOnly? ParseDate(string text)
    {
        if (!DateOnly.TryParseExact(
                text,
                ["d.M.yyyy", "d.M.yy"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            return null;
        }
        return date;
    }

    private static DateOnly? ReadUploadDate(FmiPageLink link)
    {
        // Only metadata explicitly attached to this schedule. Semester ranges,
        // WordPress page dates, URL directories and PDF creation dates are not upload dates.
        var element = link.Element;
        var value = element.GetAttribute("data-upload-date")
            ?? element.QuerySelector("time[datetime]")
                ?.GetAttribute("datetime");
        if (value is null)
        {
            var labelled = LabelledUploadDate.Match(element.GetAttribute("title") ?? element.TextContent);
            if (!labelled.Success)
            {
                return null;
            }
            value = labelled.Groups["date"].Value;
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

    [GeneratedRegex(
        @"^\s*(?<start>\d{1,2}\.\d{1,2}\.(?:\d{4}|\d{2}))\s*[-–—]\s*(?<end>\d{1,2}\.\d{1,2}\.(?:\d{4}|\d{2}))\s*$")]
    internal static partial Regex DateRange { get; }

    [GeneratedRegex(
        @"(?i)(?:uploaded|încărcat[ă]?|actualizat[ă]?)\s*:?\s*(?<date>\d{4}-\d{2}-\d{2}|\d{2}\.\d{2}\.\d{4})")]
    private static partial Regex LabelledUploadDate { get; }
}
