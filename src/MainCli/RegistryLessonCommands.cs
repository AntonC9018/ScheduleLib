using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Cli;

public sealed record RegistryActionOutcome(
    RegistrySyncActionKind Kind,
    string Destination,
    string Course,
    string Groups,
    DateTime Date,
    string? Topic,
    int? AttendanceCount,
    ActionState Status,
    string? Detail);

public sealed record RegistrySyncResult(
    RegistryDestination? Target,
    IReadOnlyList<RegistryActionOutcome> Outcomes,
    IReadOnlyList<RegistrySyncDiagnostic> Diagnostics);

[Command(
    "sync",
    Description =
        "Preview existing positional lesson/topic/attendance reconciliation for a teacher. Apply recomputes; configured extra-lesson policy is preserved. No speculative create retries.")]
public sealed class RegistrySyncCommand(ScopeForkFactory<RegistryLessonWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public async Task<int> Run(
        SourceArguments source,
        SettingsArguments settings,
        ResultArguments result,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        using var context = run.CreateContext(
            "registry sync",
            result,
            cancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        var lessons = new RegistryLessonRun(context, apply.Apply);
        lessons.Warnings.Add("Existing positional matching is used; updates are not a semantic minimum patch.");
        var failure = RegistryArgumentChecks.MissingProfile(settings)
            ?? await lessons.Execute(workflows, workflow => workflow.Sync(lessons, context.Cancellation.Token));
        return lessons.Finish(failure);
    }
}

[Command(
    "cleanup-intake-labs",
    Description =
        "Preview deletion of obsolete intake laboratory columns only after every scheduled lab audience has a more specific destination. Lists needed for scoped fallback are preserved. Apply deletes selected labs and their attendance.")]
public sealed class RegistryCleanupIntakeLabsCommand(ScopeForkFactory<RegistryLessonWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public async Task<int> Run(
        SourceArguments source,
        SettingsArguments settings,
        ResultArguments result,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        using var context = run.CreateContext(
            "registry cleanup-intake-labs",
            result,
            cancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        var lessons = new RegistryLessonRun(context, apply.Apply);
        lessons.Warnings.Add(
            "Deleting a laboratory column also deletes its attendance marks. Only unsafe intake-wide laboratory columns are selected.");
        var failure = RegistryArgumentChecks.MissingProfile(settings)
            ?? await lessons.Execute(
                workflows,
                workflow => workflow.CleanupIntakeLabs(lessons, context.Cancellation.Token));
        return lessons.Finish(failure);
    }
}

internal static class RegistryArgumentChecks
{
    public static CliFailure? MissingProfile(SettingsArguments settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.Profile))
        {
            return null;
        }

        return new(
            CliExit.InvalidConfiguration,
            ["Select a teacher with --profile. Use config profiles to list supported teachers."]);
    }
}

public sealed class RegistryLessonWorkflow(
    IRegistryLessonPlanner planner,
    IRegistryConnection connection,
    IRegistryAccountLock accountLock,
    RegistrySyncDiagnostics diagnostics)
{
    public Task Sync(RegistryLessonRun lessons, CancellationToken cancellationToken)
    {
        return Run(
            lessons,
            planner.PlanGroups,
            cancellationToken);
    }

    public Task CleanupIntakeLabs(RegistryLessonRun lessons, CancellationToken cancellationToken)
    {
        return Run(
            lessons,
            planner.PlanIntakeLabCleanup,
            cancellationToken);
    }

    private async Task Run(
        RegistryLessonRun lessons,
        Func<Func<IReadOnlyList<RegistrySyncAction>, Task<bool>>, CancellationToken, Task> planGroups,
        CancellationToken cancellationToken)
    {
        lessons.Target = connection.Target;
        lessons.Diagnostics = diagnostics.Items;
        diagnostics.Reported += lessons.Stream;
        try
        {
            await using var lease = await lessons.LockWhenApplying(accountLock, cancellationToken);
            // The planner discovers a course's assignments before applying its groups in sequence.
            await planGroups(plan => Process(
                    lessons,
                    plan,
                    cancellationToken),
                cancellationToken);
        }
        finally
        {
            diagnostics.Reported -= lessons.Stream;
        }
    }

    private static async Task<bool> Process(
        RegistryLessonRun lessons,
        IReadOnlyList<RegistrySyncAction> plan,
        CancellationToken cancellationToken)
    {
        foreach (var action in plan)
        {
            if (action.Enabled)
            {
                lessons.Plan(action);
            }
            else
            {
                lessons.Plan(
                    action,
                    ActionState.Omitted,
                    action.Omission);
            }
        }

        foreach (var action in plan)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!action.Enabled || !lessons.Apply)
            {
                continue;
            }

            var submission = new RegistryMutationRequest(action.Execute, cancellationToken)
            {
                CancellationPolicy = "Creates",
                AllowRefusedDeletion = action.Kind == RegistrySyncActionKind.Delete,
            };
            if (!await lessons.Submit(action, submission))
            {
                return false;
            }
        }

        return true;
    }
}

public sealed class RegistryLessonRun : RegistryRun<RegistrySyncAction, RegistryActionOutcome>
{
    private readonly HashSet<string> _streamedWarnings = new(StringComparer.Ordinal);

    internal RegistryLessonRun(CliCommandContext context, bool apply)
        : base(context, apply)
    {
    }

    public IReadOnlyList<RegistrySyncDiagnostic> Diagnostics { get; set; } = [];

    public void Stream(RegistrySyncDiagnostic diagnostic) => StreamWarning(Text(diagnostic));

    internal int Finish(CliFailure failure)
    {
        Warnings.AddRange(Diagnostics.Select(Text));
        var data = new RegistrySyncResult(
            Target,
            Outcomes,
            Diagnostics);
        return Context.Finish(Complete(failure, data) with
        {
            Summary = new
            {
                target = Target,
                diagnostics = Diagnostics,
                total = Outcomes.Count,
                counts = CountByStatus(),
            },
            Actions = Outcomes.Select(x => $"{x.Kind.ToLowercaseValue()}: {x.Status.ToWire()}")
                .ToArray(),
            ShouldWriteWarning = warning => !_streamedWarnings.Contains(warning),
        });
    }

    protected override RegistryActionOutcome Describe(
        RegistrySyncAction action,
        ActionState status,
        string? detail)
    {
        return new(
            Kind: action.Kind,
            Destination: action.Destination,
            Course: action.Course,
            Groups: action.Groups,
            Date: action.Date,
            Topic: action.Topic,
            AttendanceCount: action.AttendanceCount,
            Status: status,
            Detail: detail);
    }

    protected override ActionState StatusOf(RegistryActionOutcome outcome) => outcome.Status;

    protected override void Render(RegistryActionOutcome outcome)
    {
        var line =
            $"{outcome.Kind.ToLowercaseValue()} {outcome.Date:yyyy-MM-dd HH:mm} {outcome.Course} ({outcome.Groups}): {outcome.Status.ToWire()} {outcome.Detail}";
        Context.Output.WriteHuman(line);
    }

    private protected override CliFailure Classify(Exception error)
    {
        return CliRegistryFailure.Classify(
            error,
            attempted: Attempted,
            grades: false);
    }

    private protected override void OnSubmitted(RegistrySyncAction action, RegistryMutationOutcome outcome)
    {
        if (!outcome.DeletionRefused)
        {
            return;
        }

        var warning =
            $"{action.Course} ({action.Groups}), {action.Date:yyyy-MM-dd HH:mm}, {action.Destination}: {outcome.Detail}";
        Warnings.Add(warning);
        StreamWarning(warning);
    }

    private static string Text(RegistrySyncDiagnostic diagnostic) =>
        $"{diagnostic.Kind.ToWire()}: {diagnostic.Course} ({diagnostic.Group}). {diagnostic.Detail}";

    private void StreamWarning(string text)
    {
        if (!_streamedWarnings.Add(text))
        {
            return;
        }

        try
        {
            Context.Output.WriteWarning(text);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new GeneralCliOutputStreamingException("Output streaming failed.", error);
        }
    }
}
