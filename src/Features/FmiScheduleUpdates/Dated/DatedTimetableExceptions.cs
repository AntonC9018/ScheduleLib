namespace FmiScheduleUpdates;

/// <summary>Something in a timetable with dates isn't written in a way that is known.</summary>
public abstract class DatedTimetableException(string message) : FormatException(message);

public sealed class PartTimeSheetWithoutGroupsException()
    : DatedTimetableException("The sheet has no row of groups.");

public sealed class PartTimeSheetWithoutLabelsException()
    : DatedTimetableException("The groups start in the first column, where the days should be.");

public sealed class DatedRowWithoutDayException()
    : DatedTimetableException("There is a lesson in a row without a day.");

public sealed class UnexpectedDayException(string text)
    : DatedTimetableException($"'{text}' isn't a day with its date.")
{
    public string Text { get; } = text;
}

public sealed class WrongDayOfWeekException(DateOnly date, string text)
    : DatedTimetableException($"{date:yyyy-MM-dd} is a {date.DayOfWeek}, but the day says '{text}'.")
{
    public DateOnly Date { get; } = date;
    public string Text { get; } = text;
}

public sealed class EntryWithoutCourseException(string detail)
    : DatedTimetableException($"'{detail}' doesn't follow a course.")
{
    public string Detail { get; } = detail;
}

public sealed class EntryWithoutTimeException(string course)
    : DatedTimetableException($"'{course}' has no time.")
{
    public string Course { get; } = course;
}

public sealed class UnexpectedEntryTimeException(string text)
    : DatedTimetableException($"'{text}' isn't a time.")
{
    public string Text { get; } = text;
}

public sealed class UnknownLessonTypeNoteException(string note)
    : DatedTimetableException($"'{note}' isn't a type of lesson.")
{
    public string Note { get; } = note;
}

public sealed class TextWithoutEntriesException()
    : DatedTimetableException("The text names no course.");

public sealed class MisplacedExamCellException(int dayCount, int groupCount)
    : DatedTimetableException($"The cell is in {dayCount} rows of days and {groupCount} columns of groups.")
{
    public int DayCount { get; } = dayCount;
    public int GroupCount { get; } = groupCount;
}

public sealed class UnexpectedExamGroupException(string header)
    : DatedTimetableException($"'{header}' isn't a group.")
{
    public string Header { get; } = header;
}

public sealed class UnexpectedExamLanguageException(string language)
    : DatedTimetableException($"An English group can't have its exams in '{language}' with another group.")
{
    public string Language { get; } = language;
}

public sealed class UnknownExamGroupException(string group)
    : DatedTimetableException($"'{group}' has no weekly timetable.")
{
    public string Group { get; } = group;
}

/// <summary>The program asks for a kind of timetable that has no reader.</summary>
public sealed class UnsupportedDatedSourceKindException(DatedSourceKind kind)
    : NotSupportedException($"There is no reader for {kind}.")
{
    public DatedSourceKind Kind { get; } = kind;
}
