using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using ScheduleLib;

namespace FmiScheduleUpdates;

/// <summary>One lesson or exam as the text of a timetable gives it.</summary>
internal sealed record TimetableEntry
{
    /// <summary>Null when the text leaves it to the place of the entry in the timetable.</summary>
    public required TimeOnly? Start { get; init; }

    public required TimeOnly? End { get; init; }

    /// <summary>More than one when the lesson is, for example, both a seminar and a lab.</summary>
    public required ImmutableArray<LessonType> Types { get; init; }

    public required string Course { get; init; }
    public required SubGroup SubGroup { get; init; }
    public required ImmutableArray<string> Teachers { get; init; }
    public required ImmutableArray<string> Rooms { get; init; }

    /// <summary>
    /// Reads texts such as "I. Algebra (lab), A. Popa, 145/4" and "8:00 Algebra A.Popa 145/4", with any
    /// number of entries in a row. A course starts where neither a time, a teacher nor a room stands.
    /// </summary>
    /// <param name="text">
    /// The courses of an exam are on lines of their own: two lines are an exam in two courses.
    /// </param>
    /// <param name="type">What an entry is when its text doesn't say it.</param>
    public static ImmutableArray<TimetableEntry> ParseAll(string text, LessonType type)
    {
        var parser = new TimetableTextParser(type);
        return parser.Parse(text);
    }
}

internal sealed partial class TimetableTextParser
{
    private static readonly char[] Separators = [' ', '\n', '\r', '\t', ',', ';'];

    private readonly List<EntryDraft> _entries = [];
    private TimeOnly? _start;
    private TimeOnly? _end;
    private readonly LessonType _defaultType;
    private LessonType _type;
    private SubGroup _subGroup = SubGroup.All;
    private EntryDraft? _current;

    public TimetableTextParser(LessonType defaultType)
    {
        _defaultType = defaultType;
        _type = defaultType;
    }

    private sealed class EntryDraft
    {
        public required TimeOnly? Start { get; init; }
        public required TimeOnly? End { get; init; }

        /// <summary>What it is when <see cref="Types"/> is empty.</summary>
        public required LessonType DefaultType { get; init; }

        public required List<LessonType> Types { get; init; }
        public required ImmutableArray<string> Courses { get; init; }
        public required SubGroup SubGroup { get; init; }
        public List<string> Teachers { get; } = [];
        public List<string> Rooms { get; } = [];
    }

    public ImmutableArray<TimetableEntry> Parse(string text)
    {
        int position = 0;
        foreach (Match token in Token.Matches(text))
        {
            ReadWords(text[position..token.Index]);
            ReadToken(token);
            position = token.Index + token.Length;
        }
        ReadWords(text[position..]);

        ShareLastRooms();
        return [.. _entries.SelectMany(Complete)];
    }

    private void ReadToken(Match token)
    {
        if (token.Groups["start"] is { Success: true } start)
        {
            _start = ParseTime(start.Value);
            _end = token.Groups["end"] is { Success: true } end
                ? ParseTime(end.Value)
                : null;
            _type = _defaultType;
            _current = null;
        }
        else if (token.Groups["subgroup"] is { Success: true } subGroup)
        {
            _subGroup = new(subGroup.Value);
            _current = null;
        }
        else if (token.Groups["room"] is { Success: true } room)
        {
            var name = Spaces.Replace(input: room.Value, replacement: "");
            FindCurrent(name)
                .Rooms
                .Add(name);
        }
        else
        {
            var name = $"{token.Groups["initials"].Value} {token.Groups["surname"].Value}";
            FindCurrent(name)
                .Teachers
                .Add(name);
        }
    }

    private EntryDraft FindCurrent(string detail)
    {
        return _current ?? throw new EntryWithoutCourseException(detail);
    }

    private void ReadWords(string words)
    {
        var types = TypeNote.Matches(words)
            .Select(note => ParseType(note.Groups["type"].Value))
            .ToArray();
        string[] lines =
        [
            .. TypeNote.Replace(input: words, replacement: "")
                .Split('\n')
                .Select(line => Spaces.Replace(input: line, replacement: " "))
                .Select(line => line.Trim(Separators))
                .Where(line => line.Length > 0),
        ];
        if (lines is [var first, ..] && first.Equals("examen", StringComparison.OrdinalIgnoreCase))
        {
            _type = LessonType.Exam;
            lines = lines[1..];
        }

        if (lines.Length == 0)
        {
            // The type can also stand after the teacher.
            _current?.Types.AddRange(types);
            return;
        }

        if (_type != LessonType.Exam)
        {
            lines = [string.Join(' ', lines)];
        }
        _current = new()
        {
            Start = _start,
            End = _end,
            DefaultType = _type,
            Types = [.. types],
            Courses = [.. lines],
            SubGroup = _subGroup,
        };
        _entries.Add(_current);
        _subGroup = SubGroup.All;
    }

    /// <summary>Entries that end with the same room can have it written once, after the last of them.</summary>
    private void ShareLastRooms()
    {
        List<string> rooms = [];
        foreach (var entry in _entries.AsEnumerable().Reverse())
        {
            if (entry.Rooms.Count == 0)
            {
                entry.Rooms.AddRange(rooms);
            }
            rooms = entry.Rooms;
        }
    }

    private static IEnumerable<TimetableEntry> Complete(EntryDraft draft)
    {
        // An exam stays one, whatever its text says the lessons of the course are.
        ImmutableArray<LessonType> types = draft.Types.Count == 0 || draft.DefaultType == LessonType.Exam
            ? [draft.DefaultType]
            : [.. draft.Types.Distinct()];
        return draft.Courses.Select(course => new TimetableEntry
        {
            Start = draft.Start,
            End = draft.End,
            Types = types,
            Course = course,
            SubGroup = draft.SubGroup,
            Teachers = [.. draft.Teachers],
            Rooms = [.. draft.Rooms.Distinct()],
        });
    }

    private static TimeOnly ParseTime(string text)
    {
        return TimeOnly.ParseExact(
            s: text.Replace(oldChar: '.', newChar: ':'),
            format: "H:mm",
            CultureInfo.InvariantCulture);
    }

    private static LessonType ParseType(string name)
    {
        return name.ToLowerInvariant() switch
        {
            "lab" => LessonType.Lab,
            "sem" => LessonType.Seminar,
            "prel" or "pel" => LessonType.Prelegere,
            "curs" => LessonType.Curs,
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }

    [GeneratedRegex(
        """
        (?<![\d.:/])(?<start>\d{1,2}[.:]\d{2})(?:\s*-\s*(?<end>\d{1,2}[.:]\d{2}))?(?![\d/])
        |
        # "I. Tican" on a line of its own is a teacher, "I. Algebra (lab)" is the first subgroup.
        ^[^\S\n]*(?<subgroup>I{1,3})\s*(?::|\.(?=[^,\n]*\())
        |
        (?<!\d)(?<room>\d{1,3}[a-zA-Z]?\s?/\s?(?:\d\p{L}*|\p{L}))
        |
        (?<![\p{L}.])(?<initials>\p{Lu}\p{Ll}?\.(?:\s?-\s?\p{Lu}\.)?)\s?(?<surname>\p{Lu}\p{Ll}+(?:-\p{Lu}\p{Ll}+)?)
        """,
        RegexOptions.IgnorePatternWhitespace | RegexOptions.Multiline)]
    private static partial Regex Token { get; }

    [GeneratedRegex(@"\(\s*(?<type>prel|pel|curs|sem|lab)\.?\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex TypeNote { get; }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces { get; }
}
