namespace ScheduleLib.Cli;

/// <summary>
/// Diagnostics written after the result, such as teardown failures and logs of services as they
/// end, go to the result's output, so they share its <c>command</c> and <c>runId</c> and continue
/// its stderr <c>seq</c>.
/// </summary>
public sealed class CliRun : IDisposable
{
    private readonly Lock _lock = new();
    private CliOutput? _resultOutput;
    private IDisposable? _logging;

    internal CliRun()
    {
    }

    public CliCommandContext CreateContext(
        string command,
        ResultArguments arguments,
        CancellationToken token)
    {
        return new(
            command,
            arguments,
            token,
            this);
    }

    /// <returns>Whether the run had no output for its result yet.</returns>
    internal bool TryAdopt(CliOutput output)
    {
        lock (_lock)
        {
            if (_resultOutput is not null)
            {
                return false;
            }

            Take(output);
            return true;
        }
    }

    internal CliOutput ResultOutput(StartupRequest request)
    {
        lock (_lock)
        {
            if (_resultOutput is { } taken)
            {
                return taken;
            }

            var runId = Guid.NewGuid()
                .ToString("N");
            var output = new CliOutput(
                command: "cli",
                runId: runId,
                json: false,
                jsonl: request.UsesJsonlOutput);
            Take(output);
            return output;
        }
    }

    private void Take(CliOutput output)
    {
        _resultOutput = output;
        _logging = CliLogging.Use(output);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _logging?.Dispose();
            _logging = null;
        }
    }
}
