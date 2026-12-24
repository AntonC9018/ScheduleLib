using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Anton.Utilities.DependencyInjection.ScopePlans;

namespace ScheduleLib.Cli;

/// <summary>
/// What an export reports. The workflow fills it in as it goes, so a failure still reports what was
/// counted before it.
/// </summary>
public abstract class ExportResult
{
    [JsonPropertyOrder(-2)] public string? OutputDirectory { get; internal set; }

    /// <summary>The counts shown in the closing line, such as <c>12 lessons</c>.</summary>
    internal abstract string Counts { get; }
}

public interface IExportWorkflow<TResult> where TResult : ExportResult
{
    Task Run(ExportRun<TResult> export, CancellationToken cancellationToken);
}

public sealed record ExportRequest(string Command, OutputArguments Destination, ResultArguments Result)
{
    public InputFailureOptions Failures { get; init; } = new()
    {
        PublishesArtifacts = true,
    };

    /// <summary>The JSON result of a cancelled export says so instead of calling it failed or partial.</summary>
    public bool JsonReportsCancellation { get; init; }
}

/// <summary>One export: the result it reports and the artifacts it publishes.</summary>
public sealed class ExportRun<TResult> where TResult : ExportResult
{
    private readonly CliCommandContext _context;

    internal ExportRun(
        CliCommandContext context,
        CommandArtifacts artifacts,
        TResult result)
    {
        _context = context;
        Artifacts = artifacts;
        Result = result;
    }

    public TResult Result { get; }

    public CommandArtifacts Artifacts { get; }

    public string RunId => _context.RunId;

    public List<string> Warnings => _context.Warnings;

    public void ReportInputError(ICliMessage message) => _context.ReportInputError(message);
}

internal static class ExportRunner
{
    public static async Task<int> Export<TWorkflow, TResult>(
        this CliRun run,
        ScopeForkFactory<TWorkflow> workflows,
        ExportRequest request,
        CancellationToken cancellationToken)
        where TWorkflow : class, IExportWorkflow<TResult>
        where TResult : ExportResult, new()
    {
        using var context = run.CreateContext(
            request.Command,
            request.Result,
            cancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        var token = context.Cancellation.Token;
        var result = new TResult();
        try
        {
            token.ThrowIfCancellationRequested();
            if (request.Destination.Directory is { } destination)
            {
                CliRuntime.ResolvePath(destination);
            }

            var artifacts = new CommandArtifacts(context, request.Destination);
            var export = new ExportRun<TResult>(
                context,
                artifacts,
                result);
            await workflows.RunAsync(_ => { },
                workflow => workflow.Run(export, token),
                token);
            return await Finish(CliExit.Success, []);
        }
        catch (Exception error)
        {
            var failure = context.ClassifyInputFailure(error, request.Failures);
            return await Finish(failure.ExitCode, failure.Errors);
        }

        async Task<int> Finish(int exit, string[] errors)
        {
            var paths = await context.CompleteArtifacts(exit);
            var partial = paths.Length > 0;
            result.OutputDirectory = context.Artifacts?.DirectoryPath;
            var summary = JsonSerializer.SerializeToNode(result, JsonSerializerOptions.Web)!
                .AsObject();
            summary.Add("artifactCount", JsonValue.Create(paths.Length));
            return context.Finish(new CliCompletion<TResult>(
                exit,
                errors,
                result)
            {
                Summary = summary,
                Paths = paths,
                Status = CliCommandContext.Status(exit, partial: partial),
                JsonStatus = CliCommandContext.Status(
                    exit,
                    partial: partial,
                    cancellation: request.JsonReportsCancellation),
                RenderHuman = status =>
                {
                    // A run that stopped before it opened the folder has none to name.
                    var folder = result.OutputDirectory is { } directory ? $" in {directory}" : "";
                    context.Output.WriteHuman($"{status}: {result.Counts}, {paths.Length} artifacts{folder}.");
                },
            });
        }
    }
}
