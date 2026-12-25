using Anton.Utilities.DependencyInjection.ScopePlans;

namespace ScheduleLib.Cli;

/// <summary>What a synchronization did remotely, including the exit code and errors that report it.</summary>
public interface IRemoteSyncResult
{
    int ExitCode { get; }

    string[] Errors { get; }

    string[] Warnings { get; }
}

/// <summary>
/// One synchronization. Its result is reported even when ending the command's services fails
/// afterwards, because remote changes may already be applied.
/// </summary>
public sealed class RemoteRun<TResult> where TResult : class, IRemoteSyncResult
{
    private readonly CliCommandContext _context;

    internal RemoteRun(CliCommandContext context, bool apply)
    {
        _context = context;
        Apply = apply;
    }

    public bool Apply { get; }

    public TResult? Result { get; set; }

    public List<string> Warnings => _context.Warnings;

    public RunStatus SuccessStatus => Apply ? RunStatus.Applied : RunStatus.Preview;

    public void Stream(StreamedUpdate update) => _context.StreamUpdate(update);

    public void Stream(CalendarReport update) => _context.StreamUpdate(update);

    internal async Task<CliFailure> Execute<TWorkflow>(
        ScopeForkFactory<TWorkflow> workflows,
        Func<TWorkflow, Task> work,
        Func<Exception, CliFailure> classify)
        where TWorkflow : class
    {
        try
        {
            _context.Cancellation.Token.ThrowIfCancellationRequested();
            await workflows.RunAsync(_ => { },
                work,
                _context.Cancellation.Token);
        }
        catch (Exception error)
        {
            if (Result is { } reported)
            {
                return CliTeardown.AddToResult(new(reported.ExitCode, reported.Errors), error);
            }

            return classify(error);
        }

        var result = Result ?? throw new RemoteResultMissingException(_context.Command);
        return new(result.ExitCode, result.Errors);
    }
}

public sealed class RemoteResultMissingException(string command)
    : InvalidOperationException($"The {command} workflow ended without a result.")
{
    public string Command { get; } = command;
}
