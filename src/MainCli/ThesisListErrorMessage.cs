using System.Text;
using ScheduleLib.Theses.Parsing;

namespace ScheduleLib.Cli;

internal sealed record ThesisListErrorMessage(ThesisListError Error) : ICliMessage
{
    public string Format(IFormatProvider provider)
    {
        var problem = DescribeProblem(Error.Problem);
        var message = new StringBuilder();
        message.Append(provider, $"Theses list, sheet '{Error.SheetName}', row {Error.RowNumber}: {problem}");
        if (Error.CellText is { } cellText)
        {
            message.Append(provider, $" Text: '{cellText}'.");
        }
        if (Error.Cause is { } cause)
        {
            message.Append(provider, $" {cause.Message}");
        }
        return ReplaceControlChars(message.ToString());
    }

    /// <summary>The workbook must not be able to break lines or send commands to the terminal.</summary>
    private static string ReplaceControlChars(string text)
    {
        var chars = text.Select(x => char.IsControl(x) ? ' ' : x);
        return string.Concat(chars);
    }

    private static string DescribeProblem(ThesisListProblem problem)
    {
        return problem switch
        {
            ThesisListProblem.GroupMissing => "the student has no group.",
            ThesisListProblem.TitleMissing => "the thesis has no title.",
            ThesisListProblem.TitleUnreadable => "cannot read a thesis title.",
            ThesisListProblem.StudentNameUnreadable => "cannot read the student name; thesis skipped.",
            ThesisListProblem.SupervisorNameMissing => "the supervisor is missing; thesis skipped.",
            ThesisListProblem.SupervisorNameUnreadable => "cannot read the supervisor name; thesis skipped.",
            _ => throw new ArgumentOutOfRangeException(
                nameof(problem),
                problem,
                "Unknown theses list problem."),
        };
    }
}
