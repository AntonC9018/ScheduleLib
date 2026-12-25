using Anton.Utilities.DependencyInjection.ScopePlans;

namespace ScheduleLib.Cli;

/// <summary>
/// A teardown failure cannot change a result already written, so no second result follows: the
/// failure is an error on the result's output, and only a successful exit changes to unexpected.
/// </summary>
internal static class CliTeardown
{
    public static async Task<int> EndAfterResult(
        IAsyncDisposable services,
        string description,
        int exit,
        CliOutput output)
    {
        try
        {
            await services.DisposeAsync();
            return exit;
        }
        catch (Exception e)
        {
            return ReportAfterResult(
                e,
                description,
                exit,
                output);
        }
    }

    /// <summary>What failed while cleaning up after the failure that decides the outcome of <paramref name="error"/>.</summary>
    public static IEnumerable<string> CleanupMessages(Exception error)
    {
        if (error is not CleanupAfterFailureException paired)
        {
            return [];
        }

        return paired.CleanupExceptions.Select(x => $"Cleaning up after the failure failed: {x.Message}");
    }

    /// <summary>The failure of the work decides the outcome; failures of cleaning up after it are reported with it.</summary>
    public static CliFailure Classify(Exception error, Func<Exception, CliFailure> classify)
    {
        var failure = classify(CleanupAfterFailureException.FailureOf(error));
        return failure with
        {
            Errors = [.. failure.Errors, .. CleanupMessages(error)],
        };
    }

    /// <summary>For a result that is not written yet, so the teardown failure becomes one of its errors.</summary>
    public static CliFailure AddToResult(CliFailure result, Exception failure)
    {
        var exit = ExitAfterFailure(result.ExitCode);
        return new(
            exit,
            [.. result.Errors, $"Ending the command's services failed: {failure.Message}"]);
    }

    public static int ReportAfterResult(
        Exception failure,
        string description,
        int exit,
        CliOutput output)
    {
        output.WriteError($"Ending {description} failed: {failure.Message}");
        return ExitAfterFailure(exit);
    }

    private static int ExitAfterFailure(int exit) => exit == CliExit.Success ? CliExit.Unexpected : exit;
}
