using System.Collections.Immutable;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib.Core.Services;
using ScheduleLib.Excel.Helper;
using Anton.Utilities;
using Anton.Utilities.Parsing;
using ScheduleLib.Parsing;

namespace ScheduleLib.Theses.Parsing;

public sealed class ThesisList
{
    public required ImmutableArray<Thesis> Items;

    /// <summary>
    /// Problems in single rows. They do not stop the parsing,
    /// so everything without a problem is still in <see cref="Items"/>.
    /// </summary>
    public required ImmutableArray<ThesisListError> Errors;
}

public enum ThesisNameLanguage
{
    Ro,
    Ru,
    En,
}

public sealed class Thesis
{
    public required Name StudentName;
    public required Name TeacherName;

    /// <summary>Null when the workbook does not say which group the student is in.</summary>
    public required string? GroupName;

    /// <summary>Contains null for each language without a title.</summary>
    public required OneForEachEnumMemberArray<ThesisNameLanguage, string?> ThesisNames;
}

/// <summary>The text of a student or supervisor, in one cell or split into two.</summary>
internal struct NameCells
{
    public string? FullName;
    public string? LastName;
    public string? FirstName;

    public override readonly string ToString()
    {
        string?[] texts = [FullName, LastName, FirstName];
        return string.Join(" | ", texts.Where(x => !string.IsNullOrWhiteSpace(x)));
    }
}

internal struct ThesisInParsing()
{
    public NameCells Student;
    public NameCells Teacher;
    public string? GroupName;
    public string? UnreadableTitle;
    public OneForEachEnumMemberArray<ThesisNameLanguage, string?> ThesisNames = new();
}

public enum ThesisType
{
    An,
    Licenta,
    Master,
}

public interface INameRemapper
{
    public Name RemapName(Name name);
}

public sealed class DoNothingNameRemapper : INameRemapper
{
    public Name RemapName(Name name)
    {
        return name;
    }
}

public sealed partial class ThesisListParser(
    INameRemapper _teacherNameRemapper,
    INameRemapper _studentNameRemapper)
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<ThesisListParser>(sp =>
        {
            var mapperTeacher = sp.GetRequiredKeyedService<INameRemapper>(NameMappingKeys.Teacher);
            var mapperStudent = sp.GetRequiredKeyedService<INameRemapper>(NameMappingKeys.Student);
            return new(_teacherNameRemapper: mapperTeacher, _studentNameRemapper: mapperStudent);
        });
    }

    private enum Column
    {
        Unknown = -1,
        Number,
        Group,
        // Headers match the first suitable column, so exact headers precede the looser keywords.
        StudentLastName,
        StudentFirstName,
        StudentName,
        MentorLastName,
        MentorFirstName,
        Mentor,
        ThesisNameRu,
        ThesisNameRo,
        ThesisNameEn,
        Count,
    }

    public ThesisList Parse(Stream file, ThesisType targetThesisType)
    {
        using var excel = new XLWorkbook(file);

        var sheet = excel.Worksheets.FirstOrDefault(s =>
        {
            if (s.Visibility != XLWorksheetVisibility.Visible)
            {
                return false;
            }
            var comparer = IgnoreDiacriticsAndCaseComparer.Instance;
            switch (targetThesisType)
            {
                case ThesisType.An:
                    if (comparer.Contains(x: s.Name, y: "an"))
                    {
                        return true;
                    }

                    return false;
                case ThesisType.Licenta:
                    if (comparer.Contains(x: s.Name, y: "licenta"))
                    {
                        return true;
                    }

                    return false;
                case ThesisType.Master:
                    if (comparer.Contains(x: s.Name, y: "master"))
                    {
                        return true;
                    }

                    return false;
                default:
                    throw Unreachable();
            }
        });

        if (sheet is null)
        {
            throw new ThesisListSheetNotFoundException(targetThesisType);
        }

        var state = new State();
        state.Action = Action.MeaningfulHeaders;
        foreach (var row in sheet.Rows())
        {
            switch (state.Action)
            {
                case Action.MeaninglessHeaders:
                    {
                        break;
                    }
                case Action.MeaningfulHeaders:
                    {
                        if (!TryReadHeaderRow(
                                row: row,
                                state: ref state))
                        {
                            break;
                        }

                        state.Action = Action.Data;
                        break;
                    }
                case Action.Data:
                    {
                        var thesis = new ThesisInParsing();
                        foreach (var cell in row.CellsWithMergedAppearingOnce())
                        {
                            ReadColumn(
                                cell,
                                ref state,
                                ref thesis);
                        }
                        AddTheses(
                            row,
                            ref state,
                            in thesis);
                        break;
                    }
            }
        }
        if (state.Action != Action.Data)
        {
            throw new ThesisListHeaderRowNotFoundException(targetThesisType);
        }
        return new ThesisList
        {
            Items = state.Result.DrainToImmutable(),
            Errors = state.Errors.DrainToImmutable(),
        };
    }

    private void AddTheses(
        IXLRow row,
        ref State state,
        in ThesisInParsing thesis)
    {
        var errors = state.Errors;

        var studentNames = ParseNamesOrReport(
            thesis.Student,
            ParseStudentNames,
            ThesisListProblem.StudentNameUnreadable);
        if (studentNames is [])
        {
            // Nobody has chosen this thesis yet, which is fine.
            return;
        }

        if (thesis.GroupName is null)
        {
            Report(ThesisListProblem.GroupMissing);
        }

        if (thesis.UnreadableTitle is { } unreadableTitle)
        {
            Report(ThesisListProblem.TitleUnreadable, cellText: unreadableTitle);
        }
        else if (thesis.ThesisNames.Storage.All(x => x is null))
        {
            Report(ThesisListProblem.TitleMissing);
        }

        var teacherNames = ParseNamesOrReport(
            thesis.Teacher,
            ParseTeacherNames,
            ThesisListProblem.SupervisorNameUnreadable);
        if (teacherNames is [])
        {
            Report(ThesisListProblem.SupervisorNameMissing);
        }

        if (studentNames is null || teacherNames is null)
        {
            return;
        }

        foreach (var studentName in studentNames)
        {
            var latinStudentName = ConfusableNamesHelper.ReplaceConfusableRussianChars(studentName);
            var mappedStudentName = _studentNameRemapper.RemapName(latinStudentName);
            foreach (var teacherName in teacherNames)
            {
                var latinTeacherName = ConfusableNamesHelper.ReplaceConfusableRussianChars(teacherName);
                var mappedTeacherName = _teacherNameRemapper.RemapName(latinTeacherName);
                state.Result.Add(new()
                {
                    GroupName = thesis.GroupName,
                    StudentName = mappedStudentName,
                    TeacherName = mappedTeacherName,
                    ThesisNames = thesis.ThesisNames,
                });
            }
        }
        return;

        List<Name>? ParseNamesOrReport(
            NameCells cells,
            Func<NameCells, List<Name>> parse,
            ThesisListProblem problem)
        {
            try
            {
                return parse(cells);
            }
            catch (Exception ex) when (ex is NameParsingException or ThesisNameException)
            {
                Report(
                    problem,
                    cellText: cells.ToString(),
                    cause: ex);
                return null;
            }
        }

        void Report(
            ThesisListProblem problem,
            string? cellText = null,
            Exception? cause = null)
        {
            errors.Add(new(
                SheetName: row.Worksheet.Name,
                RowNumber: row.RowNumber(),
                Problem: problem,
                CellText: cellText,
                Cause: cause));
        }
    }

    private static bool TryReadHeaderRow(
        IXLRow row,
        ref State state)
    {
        var columnMappings = new SizedItemArray<Column>();
        var presentColumns = new EnumBitArray<Column>();
        foreach (var cell in row.CellsWithMergedAppearingOnce())
        {
            if (!cell.TryGetValue(out string text))
            {
                continue;
            }

            var column = MatchColumn(text);
            var range = cell.ActualRange();
            if (range.RowCount() != 1)
            {
                throw cell.Exception("Row count > 1");
            }
            columnMappings.AddAt(
                range.FirstColumn()
                    .ColumnNumber(),
                new(column, range.ColumnCount()));
            if (column != Column.Unknown)
            {
                presentColumns.Set(column);
            }
        }

        var missingRequiredColumns = presentColumns
            .Flipped
            .Intersect(GetRequiredHeaderColumns(presentColumns));
        if (missingRequiredColumns.AreAnySet)
        {
            return false;
        }

        state.ColumnMappings.Clear();
        foreach (var columnMapping in columnMappings)
        {
            state.ColumnMappings.Add(columnMapping);
        }
        state.PresentColumns = presentColumns;
        return true;
    }

    private static EnumBitArray<Column> GetRequiredHeaderColumns(EnumBitArray<Column> presentColumns)
    {
        var requiredColumns = EnumBitArray<Column>.AllSet;
        requiredColumns.Clear(Column.ThesisNameEn);
        RequireOneNameLayout(
            fullName: Column.StudentName,
            lastName: Column.StudentLastName,
            firstName: Column.StudentFirstName);
        RequireOneNameLayout(
            fullName: Column.Mentor,
            lastName: Column.MentorLastName,
            firstName: Column.MentorFirstName);

        return requiredColumns;

        void RequireOneNameLayout(Column fullName, Column lastName, Column firstName)
        {
            if (presentColumns.IsSet(fullName))
            {
                requiredColumns.Clear(lastName);
                requiredColumns.Clear(firstName);
            }
            else
            {
                requiredColumns.Clear(fullName);
            }
        }
    }

    private static void ReadColumn(
        IXLCell cell,
        ref State state,
        ref ThesisInParsing thesis)
    {
        var range = cell.ActualRange();
        if (!state.ColumnMappings.TryFind(
                range.FirstColumn()
                    .ColumnNumber(),
                out var column))
        {
            return;
        }
        var text = ReadText(cell);
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        switch (column)
        {
            case Column.StudentName:
                {
                    thesis.Student.FullName = text;
                    break;
                }
            case Column.StudentLastName:
                {
                    thesis.Student.LastName = text;
                    break;
                }
            case Column.StudentFirstName:
                {
                    thesis.Student.FirstName = text;
                    break;
                }
            case Column.Mentor:
                {
                    thesis.Teacher.FullName = text;
                    break;
                }
            case Column.MentorLastName:
                {
                    thesis.Teacher.LastName = text;
                    break;
                }
            case Column.MentorFirstName:
                {
                    thesis.Teacher.FirstName = text;
                    break;
                }
            case Column.Group:
                {
                    if (!IsExcelError(text))
                    {
                        thesis.GroupName = text.Trim();
                    }
                    break;
                }
            case Column.ThesisNameRu:
                {
                    SetTitle(ref thesis, ThesisNameLanguage.Ru);
                    break;
                }
            case Column.ThesisNameRo:
                {
                    SetTitle(ref thesis, ThesisNameLanguage.Ro);
                    break;
                }
            case Column.ThesisNameEn:
                {
                    SetTitle(ref thesis, ThesisNameLanguage.En);
                    break;
                }
        }
        return;

        void SetTitle(ref ThesisInParsing t, ThesisNameLanguage language)
        {
            if (IsExcelError(text))
            {
                t.UnreadableTitle = text;
                return;
            }
            t.ThesisNames[language] = text;
        }
    }

    /// <summary>
    /// Returns an Excel error like "#REF!" if the cell cannot be evaluated.
    /// It is not a valid name, so it gets reported when it is in the place of one.
    /// </summary>
    private static string ReadText(IXLCell cell)
    {
        const string unreadableText = "#VALUE!";
        try
        {
            if (cell.TryGetValue(out string text))
            {
                return text;
            }
            return unreadableText;
        }
        catch (InvalidOperationException)
        {
            // ClosedXML throws this for circular formulas.
            return unreadableText;
        }
    }

    private static bool IsExcelError(string text)
    {
        return ExcelErrorRegex.IsMatch(text);
    }

    [GeneratedRegex(@"^#(N/A|[A-Z0-9/_]+[!?])$")]
    private static partial Regex ExcelErrorRegex { get; }

    private static List<Name> ParseStudentNames(NameCells cells)
    {
        if (cells.FullName is not { } text)
        {
            return ParseSplitNames(cells);
        }

        var ret = new List<Name>();
        var parser = new SequenceReader(text);
        while (true)
        {
            parser.SkipWhitespace();
            while (TrySkipParenthesizedText(ref parser))
            {
                parser.SkipWhitespace();
            }
            if (parser.IsEmpty)
            {
                break;
            }

            var studentName = NameHelper.Parse(ref parser);
            ret.Add(studentName);
            if (!parser.SkipWhitespace().SkippedAny)
            {
                break;
            }
        }
        if (!parser.IsEmpty)
        {
            throw new TrailingThesisStudentNameTextException(parser.ToString());
        }
        return ret;
    }

    /// <summary>Returns only the last supervisor if there are several.</summary>
    private static List<Name> ParseTeacherNames(NameCells cells)
    {
        if (cells.FullName is { } text)
        {
            return ParseNames(text);
        }
        if (ParseSplitNames(cells) is [.., var lastTeacher])
        {
            return [lastTeacher];
        }
        return [];
    }

    private static bool TrySkipParenthesizedText(ref SequenceReader reader)
    {
        if (reader.IsEmpty)
        {
            return false;
        }
        if (reader.Current != '(')
        {
            return false;
        }

        var bparser = reader.BufferedView();
        if (!bparser.SkipUntilAny(")").Satisfied)
        {
            return false;
        }

        reader.MovePast(bparser.Position);
        return true;
    }

    private static List<Name> ParseNames(string text)
    {
        var parser = new SequenceReader(text);
        while (true)
        {
            var ret = new List<Name>();

            parser.SkipWhitespace();
            var name = NameHelper.Parse(ref parser);
            ret.Add(name);
            parser.SkipWhitespace();

            if (parser.ConsumeExactChar(','))
            {
                continue;
            }
            if (!parser.IsEmpty)
            {
                throw new TrailingThesisMentorNameTextException(parser.ToString());
            }
            return ret;
        }
    }

    private static List<Name> ParseSplitNames(NameCells cells)
    {
        var lastNames = SplitNameCell(cells.LastName);
        var firstNames = SplitNameCell(cells.FirstName);
        if (lastNames.Length != firstNames.Length)
        {
            throw new SplitThesisNameCountMismatchException(
                lastNameCount: lastNames.Length,
                firstNameCount: firstNames.Length);
        }

        var ret = new List<Name>();
        for (int i = 0; i < lastNames.Length; i++)
        {
            var fullName = $"{lastNames[i]} {firstNames[i]}";
            ret.Add(NameHelper.Parse(fullName));
        }
        return ret;
    }

    /// <summary>
    /// Returns the surname or first name of each person in the cell.
    /// Single spaces do not separate people, because they are used in double names.
    /// </summary>
    private static string[] SplitNameCell(string? text)
    {
        if (text is null)
        {
            return [];
        }

        var withoutNotes = ParenthesizedTextRegex.Replace(input: text, replacement: "");
        return PersonSeparatorRegex.Split(withoutNotes)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(JoinDoubleName)
            .ToArray();

        static string JoinDoubleName(string personText)
        {
            return DoubleNameSeparatorRegex.Replace(
                input: personText.Trim(),
                replacement: NameConstants.DoubleNameSeparator);
        }
    }

    [GeneratedRegex(@"[^\S\r\n]*\([^()]*\)")]
    private static partial Regex ParenthesizedTextRegex { get; }

    [GeneratedRegex(@"[\r\n,;]|\s{2,}")]
    private static partial Regex PersonSeparatorRegex { get; }

    [GeneratedRegex(@"\s*-\s*|\s")]
    private static partial Regex DoubleNameSeparatorRegex { get; }

    private static Column MatchColumn(string text)
    {
        text = text.Replace("\n", " ");

        for (int index = 0; index < _headerKeys.Length; index++)
        {
            if (_headerKeys[index].Any(key => MatchesHeader(text, key)))
            {
                return (Column) index;
            }
        }
        return Column.Unknown;
    }

    private static bool MatchesHeader(string text, SearchFilter key)
    {
        if (key.ExactString is { } exactString)
        {
            var trimmedText = text.Trim();
            if (IgnoreDiacriticsAndCaseComparer.Instance.Equals(x: trimmedText, y: exactString))
            {
                return true;
            }

            return false;
        }
        if (key.OrderedKeywords.Length == 0)
        {
            throw Unreachable();
        }
        if (CheckKeywords(text, key))
        {
            return true;
        }

        return false;
    }

    private static bool CheckKeywords(string text, SearchFilter key)
    {
        int keywordIndex = 0;
        var parser = new SequenceReader(text);

        while (true)
        {
            if (keywordIndex >= key.OrderedKeywords.Length)
            {
                return true;
            }

            var keyword = key.OrderedKeywords[keywordIndex];
            if (!CheckKeyword())
            {
                break;
            }
            keywordIndex += 1;
            continue;

            bool CheckKeyword()
            {
                while (true)
                {
                    parser.SkipWhitespace();
                    if (parser.IsEmpty)
                    {
                        return false;
                    }

                    var bparser = parser.BufferedView();
                    if (!bparser.SkipNotWhitespace().SkippedAny)
                    {
                        return false;
                    }

                    var word = parser.PeekSpanUntilPosition(bparser.Position);
                    parser.MoveTo(bparser.Position);

                    if (IgnoreDiacriticsAndCaseComparer.Instance.Equals(word, keyword))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static readonly ImmutableArray<SearchFilter[]> _headerKeys =
        StringSearchHelper.SetupSearchArray<Column, SearchFilter[]>(b =>
        {
            b.Set(
                Column.Number,
                [
                    new()
                    {
                        OrderedKeywords = ["nr."],
                    },
                ]);
            b.Set(
                Column.Group,
                [
                    new()
                    {
                        OrderedKeywords = ["grupa"],
                    },
                ]);
            b.Set(
                Column.StudentLastName,
                [
                    new()
                    {
                        ExactString = "nume student",
                    },
                ]);
            b.Set(
                Column.StudentFirstName,
                [
                    new()
                    {
                        ExactString = "prenume student",
                    },
                ]);
            b.Set(
                Column.StudentName,
                [
                    new()
                    {
                        OrderedKeywords = ["student"],
                    },
                ]);
            b.Set(
                Column.MentorLastName,
                [
                    new()
                    {
                        ExactString = "nume conducator",
                    },
                ]);
            b.Set(
                Column.MentorFirstName,
                [
                    new()
                    {
                        ExactString = "prenume conducator",
                    },
                ]);
            b.Set(
                Column.Mentor,
                [
                    new()
                    {
                        OrderedKeywords = ["conducatorului", "stiintific"],
                    },
                ]);
            b.Set(
                Column.ThesisNameRu,
                [
                    new()
                    {
                        OrderedKeywords = ["rusa"],
                    },
                    new()
                    {
                        OrderedKeywords = ["русский"],
                    },
                ]);
            b.Set(
                Column.ThesisNameRo,
                [
                    new()
                    {
                        OrderedKeywords = ["romana"],
                    },
                ]);
            b.Set(
                Column.ThesisNameEn,
                [
                    new()
                    {
                        OrderedKeywords = ["engleza"],
                    },
                    new()
                    {
                        OrderedKeywords = ["english"],
                    },
                ]);
        });

    private enum Action
    {
        MeaninglessHeaders,
        MeaningfulHeaders,
        Data,
    }

    private struct State()
    {
        public Action Action = Action.MeaninglessHeaders;
        public readonly SizedItemArray<Column> ColumnMappings = new();
        public EnumBitArray<Column> PresentColumns = default;
        public ImmutableArray<Thesis>.Builder Result = ImmutableArray.CreateBuilder<Thesis>();
        public readonly ImmutableArray<ThesisListError>.Builder Errors =
            ImmutableArray.CreateBuilder<ThesisListError>();
    }

    private sealed class SearchFilter
    {
        public ImmutableArray<string> OrderedKeywords = default;
        public string? ExactString = null;
    }
}

file static class ConfusableNamesHelper
{
    private static readonly IReadOnlyDictionary<char, char> Confusable = new Dictionary<char, char>
    {
        ['А'] = 'A',
        ['а'] = 'a',
        ['В'] = 'B',
        ['Е'] = 'E',
        ['е'] = 'e',
        ['К'] = 'K',
        ['М'] = 'M',
        ['Н'] = 'H',
        ['О'] = 'O',
        ['о'] = 'o',
        ['Р'] = 'P',
        ['р'] = 'p',
        ['С'] = 'C',
        ['с'] = 'c',
        ['Т'] = 'T',
        ['Х'] = 'X',
        ['х'] = 'x',
        ['у'] = 'y',
    };

    /// <summary>Fixes stray Russian letters in a Latin name. Russian names are left alone.</summary>
    public static Name ReplaceConfusableRussianChars(Name name)
    {
        var fullName = name.ToString(NameToStringParams.IncludeEverything);
        if (fullName.Any(IsUnmistakablyRussian))
        {
            return name;
        }
        if (!fullName.Any(char.IsAsciiLetter))
        {
            return name;
        }

        return new(new NameFields
        {
            LastName = ReplaceInParts(name.LastName),
            FirstName = ReplaceInParts(name.FirstName),
            Patronymic = ReplaceInParts(name.Patronymic),
        });

        static NameParts<string?> ReplaceInParts(NameParts<string?> parts)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] is { } part)
                {
                    parts[i] = ReplaceChars(part);
                }
            }
            return parts;
        }
    }

    private static string ReplaceChars(string s)
    {
        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Confusable.TryGetValue(key: chars[i], value: out var latin))
            {
                chars[i] = latin;
            }
        }

        return new string(chars);
    }

    private static bool IsUnmistakablyRussian(char c)
    {
        if (Confusable.ContainsKey(c))
        {
            return false;
        }
        if (c is >= 'Ѐ' and <= 'ӿ')
        {
            return true;
        }

        return false;
    }
}
