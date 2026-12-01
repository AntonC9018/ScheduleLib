using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ScheduleLib;
using ScheduleLib.Builders;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.GroupParser;
using ScheduleLib.Parsing.WordDoc;
using ScheduleLib.ScheduleDefaults;

namespace ScheduleFromDoc.Tests;

public sealed class WordScheduleParserWidthMappingTests
{
    [Fact]
    public void HeaderlessTableDoubleWideCellMapsByHeaderColumnMidpoints()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, autoSave: true))
        {
            var mainPart = doc.AddMainDocumentPart();
            var headerTable = CreateHeaderTable();
            var continuationTable = CreateHeaderlessDoubleWideTable();
            mainPart.Document = new Document(new Body(headerTable, continuationTable));
            mainPart.Document.Save();
        }

        stream.Position = 0;
        using var readDoc = WordprocessingDocument.Open(stream, isEditable: false);
        var context = ScheduleImportContext.Create(new()
        {
            DayNameProvider = new(),
            CourseNameUnifierConfig = Config.CourseNameUnifier,
            ParserFactory = new(new()),
            SpecializationRegistry = Config.SpecializationRegistry,
        });
        context.Schedule.GroupParseContext = GroupParseContext.Create(new()
        {
            CurrentStudyYear = new(2026),
        });

        WordScheduleParser.ParseToSchedule(new()
        {
            Context = context,
            Document = readDoc,
        });

        var schedule = context.Schedule.Build();
        var tuesdayLesson = Assert.Single(
            schedule.EnumerateAllLessons(),
            lesson => lesson.Weekly is { } weekly && weekly.Date.DayOfWeek == DayOfWeek.Tuesday);
        var groupNames = tuesdayLesson.Lesson.Groups
            .Select(id => schedule.Get(id).Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expected: ["IA2401", "IA2402"], actual: groupNames);
    }

    private static Table CreateHeaderTable()
    {
        TableCell[] headerCells =
        [
            Cell(text: "", widthDxa: 800),
            Cell(text: "", widthDxa: 800),
            Cell(text: "IA2401", widthDxa: 2000),
            Cell(text: "IA2402", widthDxa: 2000),
        ];
        var headerRow = new TableRow();
        headerRow.Append(headerCells);

        TableCell[] mondayCells =
        [
            DayCell(text: "Luni", widthDxa: 800),
            TwoLineCell(firstLine: "I", secondLine: "08:00-09:30", widthDxa: 800),
            TwoLineCell(firstLine: "Algoritmi (curs)", secondLine: "I.Popescu 101/4", widthDxa: 2000),
            Cell(text: "", widthDxa: 2000),
        ];
        var mondayRow = new TableRow();
        mondayRow.Append(mondayCells);

        return new Table(headerRow, mondayRow);
    }

    private static Table CreateHeaderlessDoubleWideTable()
    {
        // Headerless continuation table: a single grid column (gridSpan=1) with width 4000 dxa
        // spans both IA2401 [0, 2000) and IA2402 [2000, 4000), followed by an empty phantom cell.
        TableCell[] tuesdayCells =
        [
            DayCell(text: "Marti", widthDxa: 800),
            TwoLineCell(firstLine: "I", secondLine: "08:00-09:30", widthDxa: 800),
            TwoLineCell(firstLine: "Algoritmi (curs)", secondLine: "I.Popescu 101/4", widthDxa: 4000),
            Cell(text: "", widthDxa: 500),
        ];
        var tuesdayRow = new TableRow();
        tuesdayRow.Append(tuesdayCells);

        return new Table(tuesdayRow);
    }

    private static TableCell DayCell(string text, int widthDxa)
    {
        var props = new TableCellProperties(
            new TableCellWidth
            {
                Width = widthDxa.ToString(CultureInfo.InvariantCulture),
                Type = TableWidthUnitValues.Dxa,
            },
            new VerticalMerge
            {
                Val = MergedCellValues.Restart,
            });
        var paragraph = new Paragraph(new Run(new Text(text)));
        return new TableCell(props, paragraph);
    }

    private static TableCell Cell(string text, int widthDxa)
    {
        var props = new TableCellProperties(
            new TableCellWidth
            {
                Width = widthDxa.ToString(CultureInfo.InvariantCulture),
                Type = TableWidthUnitValues.Dxa,
            });
        var paragraph = new Paragraph(new Run(new Text(text)));
        return new TableCell(props, paragraph);
    }

    private static TableCell TwoLineCell(string firstLine, string secondLine, int widthDxa)
    {
        var props = new TableCellProperties(
            new TableCellWidth
            {
                Width = widthDxa.ToString(CultureInfo.InvariantCulture),
                Type = TableWidthUnitValues.Dxa,
            });
        var firstParagraph = new Paragraph(new Run(new Text(firstLine)));
        var secondParagraph = new Paragraph(new Run(new Text(secondLine)));
        return new TableCell(props, firstParagraph, secondParagraph);
    }
}
