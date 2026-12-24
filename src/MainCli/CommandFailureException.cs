namespace ScheduleLib.Cli;

/// <summary>Stops a command at a prerequisite it checks itself, with the exit code that reports it.</summary>
public abstract class CommandFailureException(int exitCode, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public int ExitCode { get; } = exitCode;
}

public sealed class TeacherProfileRequiredException()
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        "A teacher --profile is required. Use config profiles to list identities.");

public sealed class ProfileAbsentFromScheduleException(string? profile)
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        $"Selected teacher '{profile}' is absent from this schedule.")
{
    public string? Profile { get; } = profile;
}
