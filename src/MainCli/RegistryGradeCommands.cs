using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Cli;

public sealed class QuizArguments : IArgumentModel
{
    [Option("quiz-id", Description = "Required positive numeric Moodle quiz ID.")]
    public string? QuizId { get; set; }

    internal bool IsValid
    {
        get
        {
            if (QuizId is not { Length: > 0 })
            {
                return false;
            }

            if (!QuizId.All(x => x is >= '0' and <= '9'))
            {
                return false;
            }

            if (QuizId.Any(x => x != '0'))
            {
                return true;
            }

            return false;
        }
    }
}

public sealed record RegistryGradeOutcome(
    string Destination,
    string Course,
    string Groups,
    int TestNumber,
    IReadOnlyList<RegistryGradeChange> Grades,
    ActionState Status,
    string? Detail);

public sealed record RegistryGradeResult(
    RegistryDestination? Target,
    string? QuizId,
    IReadOnlyList<RegistryGradeOutcome> Outcomes,
    IReadOnlyList<RegistryGradeNotice> Notices);

[Command(
    "import-grades",
    Description =
        "Preview mapped grades from a Moodle quiz using configured teacher credentials and semester. Rounding uses nearest-even; apply rereads under the registry account lock. No automatic retries.")]
public sealed class RegistryImportGradesCommand(ScopeForkFactory<RegistryGradeWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public async Task<int> Run(
        QuizArguments quiz,
        SourceArguments source,
        SettingsArguments settings,
        ResultArguments result,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        using var context = run.CreateContext(
            "registry import-grades",
            result,
            cancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        var grades = new RegistryGradeRun(
            context,
            quiz.QuizId,
            apply.Apply);
        grades.Warnings.Add(
            "Existing name/course/year mapping and last graded attempt policy are used. Moodle report page size is 2000; larger reports are unsupported.");
        var failure = CheckArguments(quiz, settings)
            ?? await grades.Execute(
                workflows,
                workflow => workflow.Run(
                    grades,
                    quiz.QuizId!,
                    context.Cancellation.Token));
        return grades.Finish(failure);
    }

    private static CliFailure? CheckArguments(QuizArguments quiz, SettingsArguments settings)
    {
        if (!quiz.IsValid)
        {
            return new(CliExit.InvalidArguments, ["--quiz-id must be a positive numeric Moodle quiz ID."]);
        }

        if (RegistryArgumentChecks.MissingProfile(settings) is { } missingProfile)
        {
            return missingProfile;
        }

        return null;
    }
}

public sealed class RegistryGradeWorkflow(
    IRegistryGradePlanner planner,
    IRegistryConnection connection,
    IRegistryAccountLock accountLock)
{
    public async Task Run(
        RegistryGradeRun grades,
        string quizId,
        CancellationToken cancellationToken)
    {
        grades.Target = connection.Target;
        await using var lease = await grades.LockWhenApplying(accountLock, cancellationToken);
        // Every invocation derives current remote state; no preview transaction is replayed.
        var plan = await planner.Plan(quizId, cancellationToken);
        grades.Report(plan.Notices);
        foreach (var action in plan.Actions)
        {
            grades.Plan(action);
        }

        foreach (var action in plan.Actions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!grades.Apply)
            {
                continue;
            }

            var submission = new RegistryMutationRequest(action.Execute, cancellationToken)
            {
                CancellationPolicy = "Forms",
            };
            if (!await grades.Submit(action, submission))
            {
                return;
            }
        }
    }
}

public sealed class RegistryGradeRun : RegistryRun<RegistryGradeAction, RegistryGradeOutcome>
{
    private readonly string? _quizId;
    private readonly List<RegistryGradeNotice> _notices = [];

    internal RegistryGradeRun(
        CliCommandContext context,
        string? quizId,
        bool apply)
        : base(context, apply)
    {
        _quizId = quizId;
    }

    public void Report(IReadOnlyList<RegistryGradeNotice> notices)
    {
        _notices.AddRange(notices);
        Warnings.AddRange(notices.Select(x => $"{x.Kind.ToWire()}: {x.Detail}"));
    }

    internal int Finish(CliFailure failure)
    {
        var data = new RegistryGradeResult(
            Target,
            _quizId,
            Outcomes,
            _notices);
        return Context.Finish(Complete(failure, data) with
        {
            Summary = new
            {
                target = Target,
                quizId = _quizId,
                total = Outcomes.Count,
                counts = CountByStatus(),
                notices = _notices,
            },
            Actions = Outcomes.Select(x => $"grades: {x.Status.ToWire()}").ToArray(),
        });
    }

    protected override RegistryGradeOutcome Describe(
        RegistryGradeAction action,
        ActionState status,
        string? detail)
    {
        return new(
            Destination: action.Destination,
            Course: action.Course,
            Groups: action.Groups,
            TestNumber: action.TestNumber,
            Grades: action.Grades,
            Status: status,
            Detail: detail);
    }

    protected override ActionState StatusOf(RegistryGradeOutcome outcome) => outcome.Status;

    protected override void Render(RegistryGradeOutcome outcome)
    {
        var output = Context.Output;
        var testResult =
            $"Testarea {outcome.TestNumber} {outcome.Course} ({outcome.Groups}) {outcome.Destination}: {outcome.Status.ToWire()} {outcome.Detail}";
        output.WriteHuman(testResult);
        foreach (var grade in outcome.Grades)
        {
            output.WriteHuman(
                $"  {grade.Student}: {grade.SourceGrade} -> {grade.RoundedGrade} (previous {grade.PreviousGrade})");
        }
    }

    private protected override CliFailure Classify(Exception error)
    {
        return CliRegistryFailure.Classify(
            error,
            attempted: Attempted,
            grades: true);
    }
}
