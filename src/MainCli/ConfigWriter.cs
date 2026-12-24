namespace ScheduleLib.Cli;

public sealed record ConfigEditRequest(
    string Verb,
    string Key,
    string? Value,
    ConfigScopeArguments Scope,
    SettingsArguments Settings,
    ResultArguments Output,
    CancellationToken CancellationToken,
    string? Item = null);

/// <summary>Edits one settings file and reports what changed.</summary>
public sealed class ConfigWriter(SettingsEditor editor, CliRun run)
{
    public async Task<int> Run(ConfigEditRequest request)
    {
        using var context = run.CreateContext(
            $"config {request.Verb}",
            request.Output,
            request.CancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        SettingsEdit? edit = null;
        var outcome = new CliFailure(CliExit.Success, []);
        try
        {
            edit = await editor.Edit(CreateEdit(request), context.Cancellation.Token);
        }
        catch (Exception error)
        {
            outcome = CliConfigExecution.ClassifyWrite(error);
        }

        return CliConfigExecution.Finish(new ConfigFinishRequest<SettingsEdit?>(
            Context: context,
            Outcome: outcome,
            Data: edit,
            Verb: request.Verb));
    }

    private static SettingsEditRequest CreateEdit(ConfigEditRequest request)
    {
        var scope = ParseScope(request.Scope.Scope);
        var selection = SettingsSelection.From(request.Settings);
        var operation = request.Verb is "remove" or "clear" ? request.Verb : null;
        return new(
            Selection: selection,
            Scope: scope,
            Key: request.Key,
            Value: request.Value,
            Unset: request.Verb == "unset",
            Operation: operation,
            Item: request.Item);
    }

    private static SettingsScope ParseScope(string? scope)
    {
        return scope switch
        {
            "user" => SettingsScope.User,
            "project" => SettingsScope.Project,
            _ => throw new SettingsScopeRequiredException(),
        };
    }
}

public sealed class SettingsScopeRequiredException()
    : CommandFailureException(CliExit.InvalidArguments, "--scope user|project is required.");
