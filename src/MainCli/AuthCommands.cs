using CommandDotNet;

namespace ScheduleLib.Cli;

public sealed partial class Commands
{
    [Subcommand] public AuthCommands? Auth { get; set; }
}

// Enum names are the public command literals (CommandDotNet matches case exactly).
public enum AuthProvider
{
    google,
    microsoft,
}

public sealed class AuthProviderArguments : IArgumentModel
{
    [Operand("provider", Description = "Authentication provider: google or microsoft.")]
    public AuthProvider Provider { get; set; }
}

[Command("auth", Description = "Manage local authorization; only login initiates browser consent.")]
public sealed class AuthCommands
{
    [Subcommand] public AuthLoginCommand? Login { get; set; }

    [Subcommand] public AuthStatusCommand? Status { get; set; }

    [Subcommand] public AuthLogoutCommand? Logout { get; set; }
}

[Command(
    "login",
    Description =
        "Explicitly authorize the selected teacher for the chosen provider using configured client settings.")]
public sealed class AuthLoginCommand(AuthRunner runner)
{
    [DefaultCommand]
    public Task<int> Run(
        AuthProviderArguments provider,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return runner.Run(
            new(
                Verb: "login",
                provider.Provider,
                output,
                cancellationToken),
            (
                authorization, profile,
                token) => authorization.Login(profile, token));
    }
}

[Command(
    "status",
    Description = "Inspect local teacher/client authorization without contacting providers or loading schedules.")]
public sealed class AuthStatusCommand(AuthRunner runner)
{
    [DefaultCommand]
    public Task<int> Run(
        AuthProviderArguments provider,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return runner.Run(
            new(
                Verb: "status",
                provider.Provider,
                output,
                cancellationToken),
            (
                _, _,
                _) => Task.CompletedTask);
    }
}

[Command(
    "logout",
    Description = "Delete local authorization for this teacher's accounts. No cloud revocation is performed.")]
public sealed class AuthLogoutCommand(AuthRunner runner)
{
    [DefaultCommand]
    public Task<int> Run(
        AuthProviderArguments provider,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return runner.Run(
            new(
                Verb: "logout",
                provider.Provider,
                output,
                cancellationToken),
            (
                authorization, profile,
                token) => authorization.Logout(profile, token));
    }
}
