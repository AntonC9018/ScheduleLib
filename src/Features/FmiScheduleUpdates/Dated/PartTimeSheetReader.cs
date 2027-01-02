using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Anton.Utilities;
using ScheduleLib.Excel.Helper;

namespace FmiScheduleUpdates;

/// <summary>
/// Reads the workbook of part-time students. It has a column for each group and a row for each slot of
/// each date. What the faculty hides isn't a part of the timetable.
/// </summary>
internal sealed partial class PartTimeSheetReader(DayLabel days, UnreadEntries unread)
{
    public static ImmutableArray<DatedCell> Read(
        byte[] content,
        DayLabel days,
        UnreadEntries unread)
    {
        var reader = new PartTimeSheetReader(days, unread);
        using var input = new MemoryStream(content, writable: false);
        using var workbook = new XLWorkbook(input);
        return
        [
            .. workbook.Worksheets
                .Where(sheet => sheet.Visibility == XLWorksheetVisibility.Visible)
                .SelectMany(sheet => reader.ReadSheet(sheet)),
        ];
    }

    private readonly record struct GroupColumn(int Number, string Name);

    private ImmutableArray<DatedCell> ReadSheet(IXLWorksheet sheet)
    {
        try
        {
            return [.. ReadLessons(sheet)];
        }
        catch (DatedTimetableException e)
        {
            unread.Add(
                place: $"the sheet '{sheet.Name}'",
                text: "",
                reason: e);
            return [];
        }
    }

    private IEnumerable<DatedCell> ReadLessons(IXLWorksheet sheet)
    {
        var header = sheet.RowsUsed()
            .Select(row => new GroupHeaderRow(row.RowNumber(), FindGroups(row)))
            .FirstOrDefault(row => !row.Groups.IsEmpty);
        if (header is null)
        {
            throw new PartTimeSheetWithoutGroupsException();
        }
        if (header.Groups[0].Number == 1)
        {
            throw new PartTimeSheetWithoutLabelsException();
        }

        // A merged cell is a lesson of several groups or slots. Its first column or row can be hidden.
        return sheet.RowsUsed()
            .Where(row => row.RowNumber() > header.Number)
            .Where(row => !row.IsHidden)
            .SelectMany(CellsOfGroups)
            .Select(cell => cell.ActualRange())
            .Where(range => ReadText(range.FirstCell()).Length > 0)
            .DistinctBy(range => range.RangeAddress.ToString())
            .Select(range => TryRead(range, header.Groups))
            .OfType<DatedCell>();

        IEnumerable<IXLCell> CellsOfGroups(IXLRow row)
        {
            return header.Groups.Select(group => row.Cell(group.Number));
        }
    }

    private sealed record GroupHeaderRow(int Number, ImmutableArray<GroupColumn> Groups);

    private static ImmutableArray<GroupColumn> FindGroups(IXLRow row)
    {
        return
        [
            .. row.CellsUsed()
                .Where(cell => !cell.WorksheetColumn().IsHidden)
                .Select(ReadHeader)
                .OfType<GroupColumn>(),
        ];

        static GroupColumn? ReadHeader(IXLCell cell)
        {
            var header = GroupHeader.Match(ReadText(cell));
            if (!header.Success)
            {
                return null;
            }
            return new(
                cell.WorksheetColumn().ColumnNumber(),
                header.Groups["name"].Value);
        }
    }

    private DatedCell? TryRead(IXLRange range, ImmutableArray<GroupColumn> groups)
    {
        int firstColumn = range.FirstColumn().ColumnNumber();
        int lastColumn = range.LastColumn().ColumnNumber();
        var place = range.RangeAddress.ToString()!;
        var text = ReadText(range.FirstCell());
        try
        {
            var labels = range.Worksheet.Range(
                firstCellRow: range.FirstRow().RowNumber(),
                firstCellColumn: 1,
                lastCellRow: range.LastRow().RowNumber(),
                lastCellColumn: groups[0].Number - 1);
            var first = ReadSlot(labels.FirstRow());
            var last = ReadSlot(labels.LastRow());
            return new()
            {
                Place = place,
                Date = ReadDate(labels.FirstRow()),
                Slot = first?.Number,
                Time = first is { } start && last is { } end
                    ? new(Start: start.Time.Start, End: end.Time.End)
                    : null,
                Groups =
                [
                    .. groups.Where(group => group.Number >= firstColumn && group.Number <= lastColumn)
                        .Select(group => group.Name),
                ],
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

    private DateOnly ReadDate(IXLRangeRow labels)
    {
        var label = labels.Cells()
            .Select(cell => ReadText(cell.ActualRange().FirstCell()))
            .FirstOrDefault(DayLabel.IsLabel);
        if (label is null)
        {
            throw new DatedRowWithoutDayException();
        }
        return days.Parse(label);
    }

    private readonly record struct SheetSlot(int? Number, TimeRange Time);

    private static SheetSlot? ReadSlot(IXLRangeRow labels)
    {
        var label = labels.Cells()
            .Select(cell => SlotLabel.Match(ReadText(cell)))
            .FirstOrDefault(match => match.Success);
        if (label is null)
        {
            return null;
        }

        int? slot = label.Groups["slot"] is { Success: true } numeral
            ? NumberHelper.FromRoman(numeral.Value)
            : null;
        var start = EntryTime.Parse(label.Groups["start"].Value);
        var end = EntryTime.Parse(label.Groups["end"].Value);
        return new(slot, new(Start: start, End: end));
    }

    /// <summary>The published workbooks import their cells from another one, so they hold formulas.</summary>
    private static string ReadText(IXLCell cell)
    {
        return cell.CachedValue
            .ToString(CultureInfo.InvariantCulture)
            .Trim();
    }

    [GeneratedRegex(@"^(?<name>\p{Lu}+\d{4}(?:\s*R)?)\s*\+?$")]
    private static partial Regex GroupHeader { get; }

    [GeneratedRegex(
        @"^(?:(?<slot>I{1,3}|IV|VI{0,2})\s+)?(?<start>\d{1,2}:\d{2})\s*-\s*(?<end>\d{1,2}:\d{2})$")]
    private static partial Regex SlotLabel { get; }
}
