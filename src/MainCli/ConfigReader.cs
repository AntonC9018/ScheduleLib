namespace ScheduleLib.Cli;

public readonly record struct ConfigReadRequest(
    string Verb,
    SettingsSelection Selection,
    ResultArguments Output,
    CancellationToken CancellationToken);

/// <summary>Resolves the selected settings and reports a view of them.</summary>
public sealed class ConfigReader(SettingsLoader loader, CliRun run)
{
    public async Task<int> Run(ConfigReadRequest request, Func<ResolvedSettings, object> inspect)
    {
        using var context = run.CreateContext(
            $"config {request.Verb}",
            request.Output,
            request.CancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        object? data = null;
        var outcome = new CliFailure(CliExit.Success, []);
        try
        {
            var token = context.Cancellation.Token;
            token.ThrowIfCancellationRequested();
            var resolved = await loader.Load(request.Selection, token);
            data = inspect(resolved);
        }
        catch (Exception error)
        {
            outcome = CliConfigExecution.ClassifyRead(error);
        }

        return CliConfigExecution.Finish(new ConfigFinishRequest<object?>(
            Context: context,
            Outcome: outcome,
            Data: data,
            Verb: request.Verb));
    }
}
