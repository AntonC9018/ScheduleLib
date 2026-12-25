using Microsoft.Extensions.DependencyInjection;
using ScheduleLib.Cli;

/// <summary>Runs the auth commands; without a client, reading the Microsoft configuration fails the test.</summary>
internal sealed class AuthFixture(
    MicrosoftAuthentication? microsoft = null,
    MicrosoftAuthConfig? client = null,
    Action<IServiceCollection>? configure = null) : CliFixture
{
    protected override void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IMicrosoftClientSource>(new FakeMicrosoftClientSource(client));
        if (microsoft is not null)
        {
            services.AddSingleton(microsoft);
        }

        configure?.Invoke(services);
    }

    public Task<int> Login(
        AuthProvider provider,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return Run(
            "login",
            provider,
            settings,
            output,
            cancellationToken);
    }

    public Task<int> Status(
        AuthProvider provider,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return Run(
            "status",
            provider,
            settings,
            output,
            cancellationToken);
    }

    public Task<int> Logout(
        AuthProvider provider,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return Run(
            "logout",
            provider,
            settings,
            output,
            cancellationToken);
    }

    private Task<int> Run(
        string verb,
        AuthProvider provider,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken)
    {
        var operand = new AuthProviderArguments
        {
            Provider = provider,
        };
        return RunCommand(
            ["auth", verb],
            cancellationToken,
            operand,
            settings,
            output);
    }

    private sealed class FakeMicrosoftClientSource(MicrosoftAuthConfig? client) : IMicrosoftClientSource
    {
        public MicrosoftAuthConfig Load()
        {
            Assert.NotNull(client);
            return client;
        }
    }
}
