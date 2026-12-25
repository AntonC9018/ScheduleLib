using System.Globalization;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Microsoft.Extensions.Logging;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Cli;

/// <summary>How a history command names itself in the errors it reports.</summary>
internal sealed record RegistryHistoryMessages
{
    public required string Operation { get; init; }

    public required string InvalidDirectory { get; init; }

    public required string Stopped { get; init; }

    public required string Failed { get; init; }
}

/// <summary>
/// One private history download. What failed may contain private registry data, so failures are
/// classified and logged by type but never echoed.
/// </summary>
internal sealed class RegistryHistoryRun(CliCommandContext context, ILogger logger, RegistryHistoryMessages messages)
{
    public async Task<CliFailure> Execute(
        SettingsArguments settings,
        string? localDirectory,
        Func<RegistryHistoryDirectory, CancellationToken, Task> download)
    {
        var missingArguments = new CliFailure(
            CliExit.InvalidArguments,
            ["Select --profile and an explicit --local-directory named .registry-history."]);
        if (string.IsNullOrWhiteSpace(settings.Profile))
        {
            return missingArguments;
        }

        if (string.IsNullOrWhiteSpace(localDirectory))
        {
            return missingArguments;
        }

        RegistryHistoryDirectory directory;
        try
        {
            directory = new(localDirectory);
        }
        catch (Exception error) when (error is IOException or ArgumentException)
        {
            return new(CliExit.InvalidArguments, [messages.InvalidDirectory]);
        }

        try
        {
            await download(directory, context.Cancellation.Token);
            return new(CliExit.Success, []);
        }
        catch (Exception error)
        {
            return Classify(error);
        }
    }

    public int Finish<TCounts>(
        CliFailure failure,
        TCounts counts,
        string saved) where TCounts : notnull
    {
        return context.Finish(new CliCompletion<TCounts>(
            failure.ExitCode,
            failure.Errors,
            counts)
        {
            Summary = counts,
            Status = CliCommandContext.Status(failure.ExitCode, success: RunStatus.Downloaded),
            JsonStatus = CliCommandContext.Status(
                failure.ExitCode,
                success: RunStatus.Downloaded,
                cancellation: false),
            RenderHuman = _ =>
            {
                if (failure.ExitCode == CliExit.Success)
                {
                    context.Output.WriteHuman(saved);
                }
            },
        });
    }

    private CliFailure Classify(Exception error)
    {
        if (error is OperationCanceledException && context.Cancellation.IsCancellationRequested)
        {
            return new(CliExit.Cancelled, ["Cancelled."]);
        }

        if (error is CleanupAfterFailureException paired)
        {
            var primary = Classify(paired.Failure);
            foreach (var cleanup in paired.CleanupExceptions)
            {
                TranslatedFailureLog.Unreported(
                    logger,
                    $"{messages.Operation} cleanup",
                    cleanup);
            }

            return primary with
            {
                Errors = [.. primary.Errors, "Cleaning up after the failure failed too. The cause is withheld."],
            };
        }

        if (error is RegistryAuthenticationException)
        {
            return new(CliExit.AuthenticationRequired, ["Registry authentication configuration failed."]);
        }

        if (error is LocalOperationBusyException)
        {
            return new(CliExit.Busy, ["Another local registry history operation is active."]);
        }

        TranslatedFailureLog.Unreported(
            logger,
            messages.Operation,
            error);
        if (error is RegistryHistoryException history)
        {
            var status = history.StatusCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown";
            return new(
                CliExit.IoFailure,
                [
                    $"{messages.Stopped}: {history.Failure}; phase {history.Phase}; diagnostic {history.Diagnostic}; HTTP {status}.",
                ]);
        }

        var exit = context.ClassifyInputFailure(error).ExitCode;
        return new(exit, [messages.Failed]);
    }
}
