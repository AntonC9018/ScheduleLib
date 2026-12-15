using ScheduleLib.Theses.Parsing;

namespace ScheduleLib.Cli;

internal sealed record ThesisListErrorMessage(ThesisListError Error) : ICliMessage
{
    public string Format(IFormatProvider provider)
    {
        var problem = DescribeProblem(Error.Problem);
        var message = string.Create(
            provider,
            $"Theses list, sheet '{Error.SheetName}', row {Error.RowNumber}: {problem}");
        if (Error.Cause is { } cause)
        {
            var cellText = Error.CellText?.ReplaceLineEndings(" ");
            return $"{message} Text: '{cellText}'. {cause.Message}";
        }
        return message;
    }

    private static string DescribeProblem(ThesisListProblem problem)
    {
        return problem switch
        {
            ThesisListProblem.GroupMissing => "the student has no group.",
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
