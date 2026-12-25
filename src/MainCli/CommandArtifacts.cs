namespace ScheduleLib.Cli;

/// <summary>The output directory a command publishes to; each artifact is reported as it is published.</summary>
public sealed class CommandArtifacts
{
    private readonly CliCommandContext _context;
    private readonly string? _destination;

    internal CommandArtifacts(CliCommandContext context, OutputArguments destination)
    {
        _context = context;
        _destination = destination.Directory;
    }

    public IReadOnlyList<string> PublishedPaths => _context.Artifacts?.PublishedPaths ?? [];

    /// <summary>
    /// Creates or takes over the output directory. Workflows load and check their inputs first, so a
    /// command that cannot run leaves the directory untouched.
    /// </summary>
    public async Task Open(ResolvedSettings settings, CancellationToken cancellationToken)
    {
        _context.Artifacts = await RunOutput.Create(
            output: _destination,
            command: _context.Command,
            runId: _context.RunId,
            cancellationToken,
            projectDirectory: settings.ProjectDirectory);
    }

    public async Task<string> Publish(
        string name,
        Func<Stream, CancellationToken, Task> write,
        CancellationToken cancellationToken)
    {
        var output = OpenedOutput();
        await output.Publish(
            name,
            write,
            cancellationToken);
        _context.StreamArtifacts();
        return Path.Combine(output.DirectoryPath, name);
    }

    /// <summary>Publishes the manifest, which says that every artifact of the command is there.</summary>
    public async Task Complete(CancellationToken cancellationToken, RunStatus status = RunStatus.Succeeded)
    {
        await OpenedOutput().Complete(status, cancellationToken);
        _context.StreamArtifacts();
    }

    private RunOutput OpenedOutput() => _context.Artifacts ?? throw new CommandOutputNotOpenException();
}

public sealed class CommandOutputNotOpenException()
    : InvalidOperationException("Open the command's output directory before publishing to it.");
