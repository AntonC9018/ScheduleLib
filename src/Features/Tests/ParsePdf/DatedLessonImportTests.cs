using ClosedXML.Excel;
using FmiScheduleUpdates;
using ScheduleLib;
using ScheduleLib.Builders;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.GroupParser;
using ScheduleLib.ScheduleDefaults;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace ParsePdf.Tests;

public sealed class DatedLessonImportTests
{
    private const string Algebra = "Algebra (sem), A. Popa, 145/4";
    private readonly ScheduleImportContext _context = CreateContext();

    [Fact]
    public void ALessonHasTheDateTimeAndGroupOfItsPlace()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D4").Value = Algebra;
        });

        var lesson = Assert.Single(imported.Lessons);
        Assert.Empty(imported.Unread);
        Assert.Equal(expected: new(year: 2026, month: 10, day: 26), actual: lesson.Date);
        Assert.Equal(expected: 1, actual: lesson.Slot);
        Assert.Equal(expected: new(hour: 8, minute: 0), actual: lesson.Start);
        Assert.Equal(expected: new(hour: 9, minute: 30), actual: lesson.End);
        Assert.Equal(expected: LessonType.Seminar, actual: lesson.Type);
        var attendance = Assert.Single(lesson.Attendance);
        var group = _context.Schedule.Group("MFR2601");
        Assert.Equal(expected: group.Id, actual: attendance.Group);
        Assert.Equal(expected: SubGroup.All, actual: attendance.SubGroup);
    }

    [Fact]
    public void ADayAndALessonCanTakeSeveralCells()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D5").Value = Algebra;
            sheet.Range("D5:E6")
                .Merge();
        });

        var lesson = Assert.Single(imported.Lessons);
        Assert.Equal(expected: new(year: 2026, month: 10, day: 26), actual: lesson.Date);
        Assert.Equal(expected: new(hour: 9, minute: 45), actual: lesson.Start);
        Assert.Equal(expected: new(hour: 13, minute: 0), actual: lesson.End);
        Assert.Equal(expected: 2, actual: lesson.Attendance.Length);
    }

    [Fact]
    public void ASheetWithoutGroupsDoesNotHideTheOthers()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D4").Value = Algebra;
            var notes = sheet.Workbook.AddWorksheet("note", position: 1);
            notes.Cell("A1").Value = "Orarul poate fi modificat";
        });

        Assert.Single(imported.Lessons);
        var unread = Assert.Single(imported.Unread);
        Assert.Equal(expected: "the sheet 'note'", actual: unread.Place);
    }

    [Fact]
    public void ALessonCanHaveATimeOfItsOwn()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D4").Value = $"17.00\n{Algebra}";
            sheet.Cell("D5").Value = $"13:15 -16:45\n{Algebra}";
        });

        Assert.Equal(
            expected: ["17:00 to 18:30", "13:15 to 16:45"],
            actual: imported.Lessons.Select(lesson => $"{lesson.Start:HH:mm} to {lesson.End:HH:mm}"));
        Assert.All(imported.Lessons, lesson => Assert.Null(lesson.Slot));
    }

    [Fact]
    public void WhatTheFacultyHidesIsNotRead()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D4").Value = Algebra;
            sheet.Row(4)
                .Hide();
            sheet.Cell("E5").Value = Algebra;
            sheet.Column("E")
                .Hide();
        });

        Assert.Empty(imported.Lessons);
        Assert.Empty(imported.Unread);
    }

    [Fact]
    public void AMistakeCostsOnlyItsOwnLesson()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D4").Value = Algebra;
            sheet.Cell("E4").Value = "A. Popa, 145/4";
            sheet.Cell("B7").Value = "Luni,\n27.10.2026";
            sheet.Cell("D7").Value = Algebra;
        });

        Assert.Single(imported.Lessons);
        Assert.Equal(
            expected: ["2026-10-27 is a Tuesday, but the day says 'Luni'.", "'A. Popa' doesn't follow a course."],
            actual: imported.Unread.Select(entry => entry.Reason));
    }

    [Fact]
    public void ABrokenFileIsReported()
    {
        var importer = new DatedLessonImporter(_context);

        importer.Import(new(
            Name: "the sheet",
            DatedSourceKind.PartTimeLessons,
            Content: "not a workbook"u8.ToArray()));

        Assert.Empty(importer.Lessons);
        var unread = Assert.Single(importer.Unread);
        Assert.Equal(expected: "the sheet", actual: unread.Source);
    }

    [Fact]
    public void AWrongTimeCostsOnlyItsOwnLesson()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D4").Value = Algebra;
            sheet.Cell("C5").Value = "II\n09:75-11:15";
            sheet.Cell("D5").Value = Algebra;
            sheet.Cell("D6").Value = $"25:00\n{Algebra}";
        });

        Assert.Single(imported.Lessons);
        Assert.Equal(
            expected: ["'09:75' isn't a time.", "'25:00' isn't a time."],
            actual: imported.Unread.Select(entry => entry.Reason));
    }

    [Fact]
    public void GroupsWithoutDaysBeforeThemAreReported()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D4").Value = Algebra;
            var copy = sheet.Workbook.AddWorksheet("copy");
            copy.Cell("A1").Value = "MFR2601";
            copy.Cell("A2").Value = Algebra;
        });

        Assert.Single(imported.Lessons);
        var unread = Assert.Single(imported.Unread);
        Assert.Equal(expected: "the sheet 'copy'", actual: unread.Place);
    }

    [Fact]
    public void ALessonThatStartsInAHiddenColumnStaysForTheOtherGroups()
    {
        var imported = Import(sheet =>
        {
            sheet.Cell("D4").Value = Algebra;
            sheet.Range("D4:E4")
                .Merge();
            sheet.Column("D")
                .Hide();
        });

        var lesson = Assert.Single(imported.Lessons);
        var attendance = Assert.Single(lesson.Attendance);
        var group = _context.Schedule.Group("IAFR2601");
        Assert.Equal(expected: group.Id, actual: attendance.Group);
    }

    [Fact]
    public void APageWithoutExamsDoesNotHideTheOthers()
    {
        _ = _context.Schedule.Group("I2601(ro)");
        var importer = ImportExams(
            AddTitlePage,
            AddExamPage,
            AddTitlePage);

        var exam = Assert.Single(importer.Lessons);
        Assert.Equal(expected: new(year: 2026, month: 12, day: 21), actual: exam.Date);
        var unread = Assert.Single(importer.Unread);
        Assert.Equal(expected: "page 3", actual: unread.Place);
    }

    [Fact]
    public void AFileWithoutExamsIsReported()
    {
        var importer = ImportExams(AddTitlePage);

        Assert.Empty(importer.Lessons);
        var unread = Assert.Single(importer.Unread);
        Assert.Equal(expected: "the whole file", actual: unread.Place);
    }

    [Theory]
    [InlineData("M 2601 (ro) 16", "M2601(ro)", null)]
    [InlineData("I2502 (ru) 19", "I2502(ru)", null)]
    [InlineData("IA 2601 (Dual) 12", "DU-IA2601", null)]
    [InlineData("DJ 2601 (ro+en)27", "DJ2601(ro)", "ro")]
    [InlineData("DJ 2602 (ru+en)38", "DJ2602(ru)", "ru")]
    public void ReadsTheGroupsOfExams(
        string header,
        string name,
        string? sharedLanguage)
    {
        var group = ExamGroupHeader.Parse(header);

        Assert.Equal(expected: name, actual: group.Name);
        Assert.Equal(expected: sharedLanguage, actual: group.SharedLanguage);
    }

    [Fact]
    public void StudentsOfAnEnglishGroupTakeExamsWithTheGroupOfTheirLanguage()
    {
        var romanian = _context.Schedule.Group("DJ2601(ro)");
        var english = _context.Schedule.Group("DJ2603(en)");
        _ = _context.Schedule.Group("DJ2503(en)");
        var groups = new ExamGroups(_context.Schedule);

        var found = groups.Find("DJ 2601 (ro+en)27");
        Assert.Equal(
            expected:
            [
                new(
                    romanian.Id,
                    SubGroup: SubGroup.All,
                    Language: SubGroup.All),
                new(
                    english.Id,
                    SubGroup: SubGroup.All,
                    Language: SpecialSubGroups.Ro),
            ],
            actual: found);
        Assert.Throws<UnknownExamGroupException>(() => groups.Find("DJ 2602 (ru+en)38"));
        Assert.Throws<UnexpectedExamLanguageException>(() => groups.Find("DJ 2603 (en+en)12"));
    }

    private DatedLessonImporter Import(Action<IXLWorksheet> addLessons)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("orar");
        sheet.Cell("D3").Value = "MFR2601";
        sheet.Cell("E3").Value = "IAFR2601+";
        sheet.Cell("B4").Value = "Luni,\n26.10.2026";
        sheet.Range("B4:B6")
            .Merge();
        sheet.Cell("C4").Value = "I\n 08:00-9:30";
        sheet.Cell("C5").Value = " II\n09:45-11:15";
        sheet.Cell("C6").Value = "III\n11:30-13:00";
        sheet.Cell("C7").Value = "I\n15:00-16:30";
        addLessons(sheet);
        using var content = new MemoryStream();
        workbook.SaveAs(content);

        var importer = new DatedLessonImporter(_context);
        importer.Import(new(
            Name: "the sheet",
            DatedSourceKind.PartTimeLessons,
            content.ToArray()));
        return importer;
    }

    private DatedLessonImporter ImportExams(params Action<PdfDocumentBuilder>[] addPages)
    {
        using var document = new PdfDocumentBuilder();
        foreach (var addPage in addPages)
        {
            addPage(document);
        }

        var importer = new DatedLessonImporter(_context);
        importer.Import(new(
            Name: "the exams",
            DatedSourceKind.Exams,
            document.Build()));
        return importer;
    }

    private static void AddTitlePage(PdfDocumentBuilder document)
    {
        _ = document.AddPage(PageSize.A4);
    }

    /// <summary>A day before its row and a group above its column.</summary>
    private static void AddExamPage(PdfDocumentBuilder document)
    {
        var page = document.AddPage(PageSize.A4);
        var font = document.AddStandard14Font(Standard14Font.Helvetica);
        AddCell(
            text: "I2601 (ro) 20",
            left: 250,
            bottom: 600);
        AddCell(
            text: "Luni, 21.12.2026",
            left: 50,
            bottom: 500);
        AddCell(
            text: "8:00 Algebra A. Popa 145/4",
            left: 250,
            bottom: 500);

        void AddCell(
            string text,
            double left,
            double bottom)
        {
            PdfPoint[] corners =
            [
                new(x: left, y: bottom),
                new(x: left + 200, y: bottom),
                new(x: left + 200, y: bottom + 100),
                new(x: left, y: bottom + 100),
            ];
            for (int i = 0; i < corners.Length; i++)
            {
                int next = (i + 1) % corners.Length;
                page.DrawLine(from: corners[i], to: corners[next]);
            }
            page.AddText(
                text,
                fontSize: 10,
                new(x: left + 10, y: bottom + 50),
                font);
        }
    }

    private static ScheduleImportContext CreateContext()
    {
        var context = ScheduleImportContext.Create(new()
        {
            DayNameProvider = new(),
            CourseNameUnifierConfig = Config.CourseNameUnifier,
            ParserFactory = new(new()
            {
                ProcessSpacesCourseName = Config.WhiteSpaceActionCourseName,
            }),
        });
        context.Schedule.GroupParseContext = GroupParseContext.Create(new()
        {
            CurrentStudyYear = new(2026),
        });
        return context;
    }
}
