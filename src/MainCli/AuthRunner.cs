using Anton.Utilities.DependencyInjection.ScopePlans;

namespace ScheduleLib.Cli;

public readonly record struct AuthRequest(
    string Verb,
    AuthProvider Provider,
    ResultArguments Output,
    CancellationToken CancellationToken);

public delegate Task AuthorizationChange(
    IProviderAuthorization authorization,
    string profile,
    CancellationToken token);

/// <summary>Changes a teacher's authorization at the chosen provider and reports the resulting status.</summary>
public sealed class AuthRunner(
    ScopeForkFactory<AuthWorkflow<GoogleAuthorization>> google,
    ScopeForkFactory<AuthWorkflow<MicrosoftAuthorization>> microsoft,
    CliRun run)
{
    public Task<int> Run(AuthRequest request, AuthorizationChange change)
    {
        return request.Provider switch
        {
            AuthProvider.google => Run(
                google,
                request,
                change),
            AuthProvider.microsoft => Run(
                microsoft,
                request,
                change),
            _ => throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Provider,
                "Unknown provider."),
        };
    }

    private async Task<int> Run<TAuthorization>(
        ScopeForkFactory<AuthWorkflow<TAuthorization>> workflows,
        AuthRequest request,
        AuthorizationChange change)
        where TAuthorization : class, IProviderAuthorization
    {
        using var context = run.CreateContext(
            $"auth {request.Verb} {TAuthorization.Provider}",
            request.Output,
            request.CancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        AuthStatus? status = null;
        var outcome = new CliFailure(CliExit.Success, []);
        var token = context.Cancellation.Token;

        CliFailure Classify(Exception error) =>
            TAuthorization.Classify(error, context.Cancellation.IsCancellationRequested);

        try
        {
            await workflows.RunAsync(
                _ => { },
                async workflow => status = await workflow.Run(change, token),
                token);
        }
        catch (Exception error)
        {
            outcome = status is null
                ? CliTeardown.Classify(error, Classify)
                : CliTeardown.AddToResult(outcome, error);
        }

        return Finish(
            context,
            outcome,
            status,
            TAuthorization.DisplayName);
    }

    private static int Finish(
        CliCommandContext context,
        CliFailure outcome,
        AuthStatus? data,
        string providerDisplay)
    {
        var (exit, errors) = outcome;
        var cli = context.Output;
        var status = CliCommandContext.Status(exit);

        if (data is null)
        {
            return context.Finish(new CliCompletion<AuthStatus?>(
                exit,
                errors,
                data)
            {
                Summary = data,
                Status = status,
                JsonStatus = status,
            });
        }

        for (var index = 0; index < data.Accounts.Count; index++)
        {
            var account = data.Accounts[index];
            var accountId = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            cli.EmitItem(
                id: accountId,
                status: ActionState.Completed,
                account);
        }

        return context.Finish(new CliCompletion<AuthStatus?>(
            exit,
            errors,
            data)
        {
            Summary = new
            {
                data.Provider,
                data.Profile,
                accountCount = data.Accounts.Count,
                provisioned = data.Accounts.Count != 0,
            },
            Status = status,
            JsonStatus = status,
            RenderHuman = _ =>
            {
                foreach (var account in data.Accounts)
                {
                    var stateWire = account.State.ToWire();
                    cli.WriteHuman($"{account.AccountId}: {stateWire}");
                }

                var provisioned = data.Accounts.Count == 0 ? "not provisioned" : "provisioned";
                var statusLine = $"{providerDisplay} authorization for {data.Profile}: {provisioned}";
                cli.WriteHuman(statusLine);
            },
        });
    }
}

public sealed class AuthWorkflow<TAuthorization>(ResolvedSettings settings, TAuthorization authorization)
    where TAuthorization : class, IProviderAuthorization
{
    public async Task<AuthStatus> Run(AuthorizationChange change, CancellationToken token)
    {
        var profile = settings.Profile ?? throw new TeacherProfileRequiredException();
        await change(
            authorization,
            profile,
            token);
        return await authorization.Status(profile, token);
    }
}
