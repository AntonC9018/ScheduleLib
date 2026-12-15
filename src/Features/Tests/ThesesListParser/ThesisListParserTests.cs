using ClosedXML.Excel;
using ScheduleLib.Parsing;
using ScheduleLib.Theses.Parsing;

namespace ThesesListParser.Tests;

public sealed class ThesisListParserTests
{
    private const int HeaderRow = 7;
    private const int FirstDataRow = HeaderRow + 1;

    private static readonly string[] _fullNameHeaders =
    [
        "Nr. ord.",
        "Grupa academică",
        "Nume, prenume student",
        "Numele conducatorului\nștiințific",
        "Tema tezei în română",
        "Tema tezei în rusă",
        "Tema tezei în engleză",
    ];

    private static readonly string[] _splitNameHeaders =
    [
        "Nr. crt.",
        "Anul de studii",
        "Programul de studii",
        "Grupa",
        "Zi / FR",
        "Nume student",
        "Prenume student",
        "Nume conducător",
        "Prenume conducător",
        "Tema tezei · ROMÂNĂ",
        "Тема работы · РУССКИЙ",
        "Thesis title · ENGLISH",
    ];

    private static readonly ThesisListParser _parser = new(
        _teacherNameRemapper: new DoNothingNameRemapper(),
        _studentNameRemapper: new DoNothingNameRemapper());

    private sealed record SplitNameRow
    {
        public string? Group { get; init; } = "IA2401";
        public string? StudentLastName { get; init; } = "Popescu";
        public string? StudentFirstName { get; init; } = "Ion";
        public string? MentorLastName { get; init; } = "Ionescu";
        public string? MentorFirstName { get; init; } = "Maria";
        public string? TitleRo { get; init; } = "Titlu";
        public string? TitleRu { get; init; } = "Тема";
        public string? TitleEn { get; init; } = "Title";

        public string?[] ToCells()
        {
            return
            [
                "1",
                "3",
                "Informatică Aplicată",
                Group,
                "Zi",
                StudentLastName,
                StudentFirstName,
                MentorLastName,
                MentorFirstName,
                TitleRo,
                TitleRu,
                TitleEn,
            ];
        }
    }

    [Theory]
    [InlineData("Teze de an", ThesisType.An)]
    [InlineData("Teze de licență", ThesisType.Licenta)]
    [InlineData("Teze de master", ThesisType.Master)]
    public void ParsesFullNameLayout(string sheetName, ThesisType type)
    {
        using var file = CreateWorkbook(
            sheetName,
            _fullNameHeaders,
            ["1", " IA2301 ", "Popescu Ion", "Ionescu Maria", "Titlu", "Тема", "Title"],
            ["2", "IA2302", "Rusu Ana-Maria", "Ionescu Maria", "Alt titlu", "Другая тема", "Other title"]);

        var list = _parser.Parse(file, type);
        var theses = list.Items;

        Assert.Equal(expected: 2, actual: theses.Length);
        Assert.Empty(list.Errors);
        AssertDefaultThesis(theses[0], group: "IA2301");
        Assert.Equal(expected: "Rusu Ana-Maria", actual: theses[1].StudentName.ToString());
    }

    [Theory]
    [InlineData("Proiecte de an", ThesisType.An)]
    [InlineData("Licență", ThesisType.Licenta)]
    [InlineData("Master", ThesisType.Master)]
    public void ParsesSplitNameLayout(string sheetName, ThesisType type)
    {
        var row1 = new SplitNameRow
        {
            Group = " IA2401 ",
        };
        var row2 = new SplitNameRow
        {
            StudentLastName = "Rusu ",
            StudentFirstName = " Ana-Maria",
        };
        using var file = CreateWorkbook(
            sheetName,
            _splitNameHeaders,
            row1.ToCells(),
            row2.ToCells());

        var list = _parser.Parse(file, type);
        var theses = list.Items;

        Assert.Equal(expected: 2, actual: theses.Length);
        Assert.Empty(list.Errors);
        AssertDefaultThesis(theses[0], group: "IA2401");
        Assert.Equal(expected: "Rusu Ana-Maria", actual: theses[1].StudentName.ToString());
    }

    [Fact]
    public void KeepsOnlyLastSupervisorInFullNameLayout()
    {
        using var file = CreateWorkbook(
            "An",
            _fullNameHeaders,
            ["1", "IA2301", "Popescu Ion", "Rusu Ana, Ionescu Maria", "Titlu", "Тема", "Title"]);

        var theses = _parser.Parse(file, ThesisType.An).Items;

        var thesis = Assert.Single(theses);
        Assert.Equal(expected: "Ionescu Maria", actual: thesis.TeacherName.ToString());
    }

    [Theory]
    [InlineData("Rusu\nIonescu", "Ana\nMaria")]
    [InlineData("Rusu, Ionescu", "Ana, Maria")]
    [InlineData("Rusu         Ionescu", "Ana                    Maria")]
    public void KeepsOnlyLastSupervisorInSplitNameLayout(string lastNames, string firstNames)
    {
        var thesis = Assert.Single(ParseSplitNameRow(new()
        {
            MentorLastName = lastNames,
            MentorFirstName = firstNames,
        }));

        Assert.Equal(expected: "Ionescu Maria", actual: thesis.TeacherName.ToString());
    }

    [Theory]
    [InlineData("Popescu Rusu", "Ana", "Popescu-Rusu Ana")]
    [InlineData("Popescu - Rusu", "Ana Maria", "Popescu-Rusu Ana-Maria")]
    [InlineData("Popescu (Rusu)", "Ana", "Popescu Ana")]
    [InlineData("Popescu\n(Rusu)", "Ana", "Popescu Ana")]
    public void ParsesUnusualSplitNames(string lastName, string firstName, string expected)
    {
        var thesis = Assert.Single(ParseSplitNameRow(new()
        {
            StudentLastName = lastName,
            StudentFirstName = firstName,
        }));

        Assert.Equal(expected: expected, actual: thesis.StudentName.ToString());
    }

    [Fact]
    public void ParsesSeveralStudentsInOneSplitNameRow()
    {
        var theses = ParseSplitNameRow(new()
        {
            StudentLastName = "Popescu (Munteanu)\nRusu",
            StudentFirstName = "Ion\nAna",
        });

        var names = theses.Select(x => x.StudentName.ToString());
        Assert.Equal(expected: ["Popescu Ion", "Rusu Ana"], actual: names);
        Assert.All(theses, x => Assert.Equal(expected: "Ionescu Maria", actual: x.TeacherName.ToString()));
    }

    [Theory]
    [InlineData("Иванов", "Ion", "Иванов Ion")]
    [InlineData("Сох", "Иван", "Сох Иван")]
    [InlineData("Сох", "Рома", "Сох Рома")]
    [InlineData("Сор", "Ор", "Сор Ор")] // Every letter looks Latin.
    [InlineData("Pоpescu", "Ion", "Popescu Ion")] // The first "о" is Cyrillic.
    public void ReplacesOnlyStrayRussianLettersInNames(
        string lastName,
        string firstName,
        string expected)
    {
        var thesis = Assert.Single(ParseSplitNameRow(new()
        {
            StudentLastName = lastName,
            StudentFirstName = firstName,
        }));

        Assert.Equal(expected: expected, actual: thesis.StudentName.ToString());
    }

    [Fact]
    public void ReplacesStrayRussianLettersForEachPersonSeparately()
    {
        var theses = ParseSplitNameRow(new()
        {
            StudentLastName = "Иванов\nPоpescu",
            StudentFirstName = "Иван\nIon",
        });

        var names = theses.Select(x => x.StudentName.ToString());
        Assert.Equal(expected: ["Иванов Иван", "Popescu Ion"], actual: names);
    }

    [Theory]
    [InlineData("1/0")]
    [InlineData("UNKNOWNFUNCTION(1)")]
    [InlineData("C8")] // Refers to itself.
    public void ReportsFormulasThatCannotBeEvaluated(string formula)
    {
        using var file = CreateWorkbook(
            "An",
            _fullNameHeaders,
            sheet =>
            {
                var studentCell = sheet.Cell(row: FirstDataRow, column: 3);
                studentCell.FormulaA1 = formula;
            },
            ["1", "IA2301", "", "Ionescu Maria", "Titlu", "Тема", "Title"],
            ["2", "#REF!", "Popescu Ion", "Ionescu Maria", "#N/A", "#REF!", "Title"]);

        var list = _parser.Parse(file, ThesisType.An);

        var thesis = Assert.Single(list.Items);
        Assert.Null(thesis.GroupName);
        Assert.Null(thesis.ThesisNames[ThesisNameLanguage.Ro]);
        Assert.Null(thesis.ThesisNames[ThesisNameLanguage.Ru]);
        Assert.Equal(expected: "Title", actual: thesis.ThesisNames[ThesisNameLanguage.En]);

        var studentError = list.Errors[0];
        Assert.Equal(expected: ThesisListProblem.StudentNameUnreadable, actual: studentError.Problem);
        Assert.StartsWith(expectedStartString: "#", actualString: studentError.CellText);
        Assert.IsType<NameParsingException>(studentError.Cause);

        var otherProblems = list.Errors
            .Skip(1)
            .Select(x => x.Problem);
        Assert.Equal(
            expected:
            [
                ThesisListProblem.GroupMissing,
                ThesisListProblem.TitleUnreadable,
                ThesisListProblem.TitleUnreadable,
            ],
            actual: otherProblems);
    }

    [Fact]
    public void SkipsBlankRowsAndThesesWithoutStudent()
    {
        var withoutStudent = new SplitNameRow
        {
            Group = null,
            StudentLastName = null,
            StudentFirstName = null,
        };
        var withoutStudentAndMentor = withoutStudent with
        {
            MentorLastName = null,
            MentorFirstName = null,
        };

        var withStudent = new SplitNameRow
        {
            StudentLastName = "Rusu",
            StudentFirstName = "Ana",
        };

        using var file = CreateWorkbook(
            "An",
            _splitNameHeaders,
            withoutStudent.ToCells(),
            new string?[_splitNameHeaders.Length],
            withoutStudentAndMentor.ToCells(),
            withStudent.ToCells());

        var list = _parser.Parse(file, ThesisType.An);

        AssertStudents(list, "Rusu Ana");
        Assert.Empty(list.Errors);
    }

    [Fact]
    public void ReturnsNullForMissingGroupAndTitles()
    {
        var thesis = Assert.Single(ParseSplitNameRow(new()
        {
            Group = " ",
            TitleRo = null,
            TitleRu = " ",
            TitleEn = null,
        }));

        Assert.Null(thesis.GroupName);
        Assert.All(thesis.ThesisNames.Storage, Assert.Null);
    }

    [Theory]
    [InlineData("Popescu", null, 1, 0)]
    [InlineData(null, "Ion", 0, 1)]
    [InlineData("Popescu\nRusu", "Ion", 2, 1)]
    public void ReportsStudentNamePartsThatDoNotPairUp(
        string? lastName,
        string? firstName,
        int lastNameCount,
        int firstNameCount)
    {
        var row = new SplitNameRow
        {
            StudentLastName = lastName,
            StudentFirstName = firstName,
        };
        using var file = CreateWorkbook("An", _splitNameHeaders, row.ToCells());

        var list = _parser.Parse(file, ThesisType.An);

        Assert.Empty(list.Items);
        var error = Assert.Single(list.Errors);
        Assert.Equal(expected: ThesisListProblem.StudentNameUnreadable, actual: error.Problem);
        var mismatch = Assert.IsType<SplitThesisNameCountMismatchException>(error.Cause);
        Assert.Equal(expected: lastNameCount, actual: mismatch.LastNameCount);
        Assert.Equal(expected: firstNameCount, actual: mismatch.FirstNameCount);
    }

    [Fact]
    public void ReportsAllBadRowsAndReturnsGoodOnesInSplitNameLayout()
    {
        SplitNameRow[] rows =
        [
            new(),
            new()
            {
                Group = null,
                StudentLastName = "Rusu",
            },
            new()
            {
                StudentFirstName = null,
            },
            new()
            {
                MentorLastName = null,
                MentorFirstName = null,
            },
            new()
            {
                MentorFirstName = "12",
            },
            new()
            {
                Group = null,
                StudentLastName = "?",
                MentorLastName = null,
            },
            new()
            {
                StudentLastName = "Munteanu",
            },
            new()
            {
                StudentLastName = "Rotaru",
                TitleRo = null,
                TitleRu = null,
                TitleEn = null,
            },
        ];
        var cells = rows.Select(x => x.ToCells()).ToArray();
        using var file = CreateWorkbook("Proiecte de an", _splitNameHeaders, cells);

        var list = _parser.Parse(file, ThesisType.An);

        AssertStudents(list, "Popescu Ion", "Rusu Ion", "Munteanu Ion", "Rotaru Ion");
        Assert.Null(list.Items[1].GroupName);
        ExpectedError[] expectedErrors =
        [
            new(RowIndex: 1, ThesisListProblem.GroupMissing, CellText: null),
            new(RowIndex: 2, ThesisListProblem.StudentNameUnreadable, CellText: "Popescu"),
            new(RowIndex: 3, ThesisListProblem.SupervisorNameMissing, CellText: null),
            new(RowIndex: 4, ThesisListProblem.SupervisorNameUnreadable, CellText: "Ionescu | 12"),
            new(RowIndex: 5, ThesisListProblem.StudentNameUnreadable, CellText: "? | Ion"),
            new(RowIndex: 5, ThesisListProblem.GroupMissing, CellText: null),
            new(RowIndex: 5, ThesisListProblem.SupervisorNameUnreadable, CellText: "Maria"),
            new(RowIndex: 7, ThesisListProblem.TitleMissing, CellText: null),
        ];
        AssertErrors(list, expectedErrors);
        Assert.All(list.Errors, x => Assert.Equal(expected: "Proiecte de an", actual: x.SheetName));
    }

    [Fact]
    public void ReportsAllBadRowsAndReturnsGoodOnesInFullNameLayout()
    {
        using var file = CreateWorkbook(
            "An",
            _fullNameHeaders,
            ["1", "IA2301", "Popescu", "Ionescu Maria", "Titlu", "Тема", "Title"],
            ["2", "IA2301", "Popescu Ion", null, "Titlu", "Тема", "Title"],
            ["3", "IA2301", "Popescu Ion", "Ionescu Maria; Rusu Ana", "Titlu", "Тема", "Title"],
            ["4", null, "Rusu Ana", "Ionescu Maria", "Titlu", "Тема", "Title"],
            ["5", "IA2301", "Munteanu Ion", "Ionescu Maria", "Titlu", "Тема", "Title"]);

        var list = _parser.Parse(file, ThesisType.An);

        AssertStudents(list, "Rusu Ana", "Munteanu Ion");
        ExpectedError[] expectedErrors =
        [
            new(RowIndex: 0, ThesisListProblem.StudentNameUnreadable, CellText: "Popescu"),
            new(RowIndex: 1, ThesisListProblem.SupervisorNameMissing, CellText: null),
            new(RowIndex: 2, ThesisListProblem.SupervisorNameUnreadable, CellText: "Ionescu Maria; Rusu Ana"),
            new(RowIndex: 3, ThesisListProblem.GroupMissing, CellText: null),
        ];
        AssertErrors(list, expectedErrors);
    }

    private readonly record struct ExpectedError(
        int RowIndex,
        ThesisListProblem Problem,
        string? CellText);

    private static void AssertStudents(ThesisList list, params string[] expected)
    {
        var names = list.Items.Select(x => x.StudentName.ToString());
        Assert.Equal(expected: expected, actual: names);
    }

    private static void AssertErrors(ThesisList list, ExpectedError[] expected)
    {
        var actual = list.Errors.Select(x => new ExpectedError(
            RowIndex: x.RowNumber - FirstDataRow,
            x.Problem,
            CellText: x.CellText));
        Assert.Equal(expected: expected, actual: actual);
    }

    [Theory]
    [InlineData("Prenume student")]
    [InlineData("Nume conducător")]
    [InlineData("Grupa")]
    [InlineData("Тема работы · РУССКИЙ")]
    public void FailsWhenRequiredHeaderIsMissing(string missingHeader)
    {
        var headers = _splitNameHeaders
            .Select(x => x == missingHeader ? "Altceva" : x)
            .ToArray();
        using var file = CreateWorkbook("An", headers, new SplitNameRow().ToCells());

        Assert.Throws<ThesisListHeaderRowNotFoundException>(() => _parser.Parse(file, ThesisType.An));
    }

    private static IReadOnlyList<Thesis> ParseSplitNameRow(SplitNameRow row)
    {
        return ParseSplitNameRows(row);
    }

    private static IReadOnlyList<Thesis> ParseSplitNameRows(params SplitNameRow[] rows)
    {
        var cells = rows.Select(x => x.ToCells()).ToArray();
        using var file = CreateWorkbook("An", _splitNameHeaders, cells);
        return _parser.Parse(file, ThesisType.An).Items;
    }

    private static void AssertDefaultThesis(Thesis thesis, string group)
    {
        Assert.Equal(expected: group, actual: thesis.GroupName);
        Assert.Equal(expected: "Popescu Ion", actual: thesis.StudentName.ToString());
        Assert.Equal(expected: "Ionescu Maria", actual: thesis.TeacherName.ToString());
        Assert.Equal(expected: "Titlu", actual: thesis.ThesisNames[ThesisNameLanguage.Ro]);
        Assert.Equal(expected: "Тема", actual: thesis.ThesisNames[ThesisNameLanguage.Ru]);
        Assert.Equal(expected: "Title", actual: thesis.ThesisNames[ThesisNameLanguage.En]);
    }

    private static MemoryStream CreateWorkbook(
        string sheetName,
        string[] headers,
        params string?[][] rows)
    {
        return CreateWorkbook(
            sheetName,
            headers,
            _ => { },
            rows);
    }

    /// <summary>
    /// Puts a merged title above the headers and formatted blank rows after the data,
    /// like in the real workbooks.
    /// </summary>
    private static MemoryStream CreateWorkbook(
        string sheetName,
        string[] headers,
        Action<IXLWorksheet> configure,
        params string?[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet(sheetName);
        sheet.Cell(row: 2, column: 1).Value = "Temele tezelor";
        var titleRange = sheet.Range(
            firstCellRow: 2,
            firstCellColumn: 1,
            lastCellRow: 2,
            lastCellColumn: 5);
        titleRange.Merge();

        WriteRow(HeaderRow, headers);
        for (int i = 0; i < rows.Length; i++)
        {
            WriteRow(FirstDataRow + i, rows[i]);
        }
        WriteRow(FirstDataRow + rows.Length, new string?[headers.Length]);
        configure(sheet);

        var file = new MemoryStream();
        workbook.SaveAs(file);
        file.Position = 0;
        return file;

        void WriteRow(int rowNumber, string?[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                var cell = sheet.Cell(row: rowNumber, column: i + 1);
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                if (values[i] is { } value)
                {
                    cell.Value = value;
                }
            }
        }
    }
}
