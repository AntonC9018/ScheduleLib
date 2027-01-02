using System.Collections.Immutable;
using System.Text.RegularExpressions;
using ScheduleLib.Import.Pdf;

namespace FmiScheduleUpdates;

/// <summary>
/// Reads the PDF with the exams of day students. Each page is a table with a column for each group and a
/// row for each date.
/// </summary>
internal sealed partial class ExamTableReader(DayLabel days, UnreadEntries unread)
{
    public static ImmutableArray<DatedCell> Read(
        byte[] content,
        DayLabel days,
        UnreadEntries unread)
    {
        var reader = new ExamTableReader(days, unread);
        using var input = new MemoryStream(content, writable: false);
        var pages = PdfTableReader.ReadAfterTitlePages(input);
        foreach (var missing in pages.PagesWithoutTable)
        {
            unread.Add(
                place: PlaceOf(missing.PageNumber),
                text: "",
                reason: missing);
        }
        return [.. pages.Tables.SelectMany(reader.ReadTable)];
    }

    private static string PlaceOf(int page) => $"page {page}";

    private IEnumerable<DatedCell> ReadTable(PdfScheduleTable table)
    {
        var cells = table.Cells.Where(cell => !string.IsNullOrWhiteSpace(cell.Text))
            .ToLookup(
                keySelector: cell => KindOf(cell.Text),
                elementSelector: cell => cell);
        foreach (var cell in cells[CellKind.Exams])
        {
            if (TryRead(cell) is { } exams)
            {
                yield return exams;
            }
        }

        DatedCell? TryRead(PdfTableCell cell)
        {
            var bounds = cell.Bounds;
            var place = PlaceOf(table.Page);
            // The lines of this file break wherever a column ends.
            var text = cell.Text.ReplaceLineEndings(" ");
            try
            {
                var dates = cells[CellKind.Day]
                    .Where(day => bounds.SpansRow(day.Bounds.CenterY))
                    .ToArray();
                var groups = cells[CellKind.Group]
                    .Where(group => bounds.SpansColumn(group.Bounds.CenterX))
                    .Select(group => group.Text)
                    .ToImmutableArray();
                if (dates is not [var date] || groups.IsEmpty)
                {
                    throw new MisplacedExamCellException(dayCount: dates.Length, groupCount: groups.Length);
                }
                return new()
                {
                    Place = place,
                    Date = days.Parse(date.Text),
                    Slot = null,
                    Time = null,
                    Groups = groups,
                    Text = text,
                };
            }
            catch (DatedTimetableException e)
            {
                unread.Add(
                    place: place,
                    text: text,
                    reason: e);
                return null;
            }
        }
    }

    private enum CellKind
    {
        Group,
        Day,
        Exams,
    }

    private static CellKind KindOf(string text)
    {
        if (ExamGroupHeader.IsHeader(text))
        {
            return CellKind.Group;
        }
        if (DayLabel.IsLabel(text))
        {
            return CellKind.Day;
        }
        return CellKind.Exams;
    }
}

/// <summary>
/// A group as the exam timetable names it: "IA 2601 (ro) 23", with the number of its students last. In
/// "DJ 2601 (ro+en)27" some students of the English group take the exams in Romanian, and "Dual" stands
/// for the group of the dual programme.
/// </summary>
internal sealed partial record ExamGroupHeader
{
    /// <summary>In the form that the weekly timetables have.</summary>
    public required string Name { get; init; }

    /// <summary>The language of the exams, when students of another group take them too.</summary>
    public required string? SharedLanguage { get; init; }

    public static bool IsHeader(string text) => Header.IsMatch(text);

    public static ExamGroupHeader Parse(string text)
    {
        var match = Header.Match(text);
        if (!match.Success)
        {
            throw new UnexpectedExamGroupException(text);
        }

        var name = $"{match.Groups["label"].Value}{match.Groups["number"].Value}";
        if (match.Groups["dual"].Success)
        {
            return new()
            {
                Name = $"DU-{name}",
                SharedLanguage = null,
            };
        }

        var language = match.Groups["language"].Value;
        return new()
        {
            Name = $"{name}({language})",
            SharedLanguage = match.Groups["english"].Success
                ? language
                : null,
        };
    }

    [GeneratedRegex(
        @"^\s*(?<label>\p{Lu}+)\s*(?<number>\d{4})\s*\(\s*(?:(?<dual>Dual)|(?<language>ro|ru|en)(?<english>\s*\+\s*en)?)\s*\)\s*\d*\s*$")]
    private static partial Regex Header { get; }
}
