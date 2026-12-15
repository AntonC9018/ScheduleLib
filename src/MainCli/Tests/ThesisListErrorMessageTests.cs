using System.Globalization;
using ScheduleLib.Cli;
using ScheduleLib.Parsing;
using ScheduleLib.Theses.Parsing;

public sealed class ThesisListErrorMessageTests
{
    [Fact]
    public void ReplacesControlCharactersFromWorkbook()
    {
        var error = new ThesisListError(
            SheetName: "An",
            RowNumber: 3,
            Problem: ThesisListProblem.StudentNameUnreadable,
            CellText: "\e[2JIonescu\nMaria",
            Cause: new NameParsingException("Bad \e[2J name"));

        var text = new ThesisListErrorMessage(error).Format(CultureInfo.InvariantCulture);

        const string expected =
            "Theses list, sheet 'An', row 3: cannot read the student name; thesis skipped. "
            + "Text: ' [2JIonescu Maria'. Bad  [2J name";
        Assert.Equal(expected: expected, actual: text);
    }
}
