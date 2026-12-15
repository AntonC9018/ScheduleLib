namespace ScheduleLib.Theses.Parsing;

public enum ThesisListProblem
{
    /// <summary>The thesis is returned with a null group.</summary>
    GroupMissing,

    /// <summary>There is no title in any language. The thesis is returned with null titles.</summary>
    TitleMissing,

    /// <summary>The thesis is returned with a null title in the languages that could not be read.</summary>
    TitleUnreadable,

    /// <summary>The thesis is skipped.</summary>
    StudentNameUnreadable,

    /// <summary>The thesis is skipped.</summary>
    SupervisorNameMissing,

    /// <summary>The thesis is skipped.</summary>
    SupervisorNameUnreadable,
}

/// <param name="CellText">The text that could not be read; null if there was none.</param>
/// <param name="Cause">Explains why the text is not a name; null for other problems.</param>
public readonly record struct ThesisListError(
    string SheetName,
    int RowNumber,
    ThesisListProblem Problem,
    string? CellText,
    Exception? Cause);
