using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib.Cli;

/// <summary>Runs commands through the CLI host; derived fixtures replace root registrations.</summary>
internal abstract class CliFixture
{
    protected virtual void ConfigureServices(IServiceCollection services)
    {
    }

    /// <summary>
    /// The host never starts a command whose token is already cancelled, so such a token cancels the
    /// command as it loads its settings.
    /// </summary>
    protected async Task<int> RunCommand(
        string[] command,
        CancellationToken cancellationToken,
        params IArgumentModel?[] arguments)
    {
        string[] args = [.. command, .. CliArguments.From(arguments)];
        if (!cancellationToken.IsCancellationRequested)
        {
            return await CliTestHost.Run(
                args,
                ConfigureServices,
                cancellationToken);
        }

        using var cancellation = new CancellationTokenSource();

        void CancelWhenSettingsLoad(IServiceCollection services)
        {
            ConfigureServices(services);
            services.AddSingleton(cancellation);
            services.RemoveScopeValue<ResolvedSettings>();
            services.AddInitialized<ResolvedSettings, CancelledSettings>();
        }

        return await CliTestHost.Run(
            args,
            CancelWhenSettingsLoad,
            cancellation.Token);
    }

    private sealed class CancelledSettings(CancellationTokenSource cancellation) : IInitializer<ResolvedSettings>
    {
        public async ValueTask<ResolvedSettings> InitializeAsync(CancellationToken cancellationToken)
        {
            await cancellation.CancelAsync();
            throw new OperationCanceledException(cancellation.Token);
        }
    }
}
