using System.Globalization;
using Anton.Utilities.DependencyInjection.ScopePlans;

namespace ScheduleLib.Cli;

/// <summary>
/// The changes one registry command planned and what became of each. They are reported even when the
/// command fails, because changes submitted before the failure remain applied.
/// </summary>
public abstract class RegistryRun<TAction, TOutcome> where TAction : notnull
{
    private readonly Dictionary<TAction, int> _indexes = [];
    private readonly List<TOutcome> _outcomes = [];
    private CliFailure? _stopped;

    private protected RegistryRun(CliCommandContext context, bool apply)
    {
        Context = context;
        Apply = apply;
    }

    private protected CliCommandContext Context { get; }

    public bool Apply { get; }

    public List<string> Warnings => Context.Warnings;

    /// <summary>The account the changes go to, once it is signed in.</summary>
    public RegistryDestination? Target { get; set; }

    public IReadOnlyList<TOutcome> Outcomes => _outcomes;

    /// <summary>Whether any change was submitted, whatever became of it.</summary>
    public bool Attempted { get; private set; }

    protected abstract TOutcome Describe(
        TAction action,
        ActionState status,
        string? detail);

    protected abstract ActionState StatusOf(TOutcome outcome);

    protected abstract void Render(TOutcome outcome);

    private protected abstract CliFailure Classify(Exception error);

    private protected virtual void OnSubmitted(TAction action, RegistryMutationOutcome outcome)
    {
    }

    /// <summary>Only an applied run takes the lock, since a preview changes nothing.</summary>
    public async Task<IAsyncDisposable?> LockWhenApplying(IRegistryAccountLock accountLock, CancellationToken token)
    {
        if (!Apply)
        {
            return null;
        }

        var target = Target ?? throw new RegistryTargetMissingException(Context.Command);
        return await accountLock.Acquire(target, token);
    }

    public void Plan(TAction action)
    {
        var status = Apply ? ActionState.NotAttempted : ActionState.Planned;
        Plan(
            action,
            status,
            detail: null);
    }

    public void Plan(
        TAction action,
        ActionState status,
        string? detail)
    {
        var index = _outcomes.Count;
        _indexes.Add(action, index);
        var outcome = Describe(
            action,
            status,
            detail);
        _outcomes.Add(outcome);
        Stream(index, outcome);
    }

    /// <summary>Submits one change once. False means that no further change may follow it.</summary>
    internal async Task<bool> Submit(TAction action, RegistryMutationRequest request)
    {
        var submitted = await RegistryMutation.Execute(request);
        Attempted |= submitted.SubmissionStarted;
        var index = _indexes[action];
        var outcome = Describe(
            action,
            submitted.Status,
            submitted.Detail);
        _outcomes[index] = outcome;
        Stream(index, outcome);
        OnSubmitted(action, submitted);
        if (submitted.Cancelled)
        {
            throw new OperationCanceledException();
        }

        if (!submitted.Stop)
        {
            return true;
        }

        var exit = Attempted ? CliExit.Partial : CliExit.IoFailure;
        _stopped = new(exit, submitted.Errors);
        return false;
    }

    internal async Task<CliFailure> Execute<TWorkflow>(
        ScopeForkFactory<TWorkflow> workflows,
        Func<TWorkflow, Task> work)
        where TWorkflow : class
    {
        CliFailure? completed = null;
        var token = Context.Cancellation.Token;
        var failure = await Run();
        return failure with
        {
            ExitCode = CliExit.AfterEffects(failure.ExitCode, effects: Attempted),
        };

        async Task<CliFailure> Run()
        {
            try
            {
                token.ThrowIfCancellationRequested();
                await workflows.RunAsync(_ => { },
                    Work,
                    token);
            }
            catch (Exception error)
            {
                if (completed is null)
                {
                    return Classify(error);
                }

                return CliTeardown.AddToResult(completed, error);
            }

            return completed!;
        }

        async Task Work(TWorkflow workflow)
        {
            await work(workflow);
            completed = _stopped ?? new CliFailure(CliExit.Success, []);
        }
    }

    private protected CliCompletion<TData> Complete<TData>(CliFailure failure, TData data)
    {
        return new(
            failure.ExitCode,
            failure.Errors,
            data)
        {
            Status = CliCommandContext.Status(
                failure.ExitCode,
                Apply ? RunStatus.Applied : RunStatus.Preview,
                partial: Attempted),
            WarningsFirst = true,
            RenderHuman = status =>
            {
                if (Target is { } target)
                {
                    Context.Output.WriteHuman($"{status}: {target.Destination} (account {target.Account})");
                }
            },
        };
    }

    private protected Dictionary<ActionState, int> CountByStatus()
    {
        return _outcomes.GroupBy(StatusOf)
            .ToDictionary(keySelector: x => x.Key, elementSelector: x => x.Count());
    }

    private void Stream(int index, TOutcome outcome)
    {
        var id = index.ToString(CultureInfo.InvariantCulture);
        var status = StatusOf(outcome);
        Context.StreamItem(
            id: id,
            status: status,
            outcome,
            renderHuman: () => Render(outcome));
    }
}

public sealed class RegistryTargetMissingException(string command)
    : InvalidOperationException($"The {command} workflow locks an account before naming it.")
{
    public string Command { get; } = command;
}
