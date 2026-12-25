using Microsoft.Extensions.DependencyInjection;
using ScheduleLib.Application.Config;
using ScheduleLib.Cli;

/// <summary>Runs drive publish with the portable schedule; without a provider, signing in is required.</summary>
internal sealed class DriveFixture(
    IDriveSyncProvider? provider,
    Action<IServiceCollection>? configure = null) : CliFixture
{
    protected override void ConfigureServices(IServiceCollection services)
    {
        CliTestHost.FixtureSchedule(services);
        var connector = new FakeGoogleConnector<BuiltGoogleDriveConfig, IDriveSyncProvider>(provider);
        services.AddSingleton<IGoogleConnector<BuiltGoogleDriveConfig, IDriveSyncProvider>>(connector);
        configure?.Invoke(services);
    }

    public Task<int> Publish(
        SourceArguments source,
        SettingsArguments settings,
        OutputArguments destination,
        ResultArguments result,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        return RunCommand(
            ["drive", "publish"],
            cancellationToken,
            source,
            settings,
            destination,
            result,
            apply);
    }
}

/// <summary>Runs calendar sync with the portable schedule; without a provider, signing in is required.</summary>
internal sealed class CalendarFixture(
    ICalendarSyncProvider? provider,
    Action<IServiceCollection>? configure = null) : CliFixture
{
    protected override void ConfigureServices(IServiceCollection services)
    {
        CliTestHost.FixtureSchedule(services);
        var connector = new FakeGoogleConnector<BuiltGoogleCalendarConfig, ICalendarSyncProvider>(provider);
        services.AddSingleton<IGoogleConnector<BuiltGoogleCalendarConfig, ICalendarSyncProvider>>(connector);
        configure?.Invoke(services);
    }

    public Task<int> Sync(
        SourceArguments source,
        SettingsArguments settings,
        ResultArguments result,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        return RunCommand(
            ["calendar", "sync"],
            cancellationToken,
            source,
            settings,
            result,
            apply);
    }
}

internal sealed class FakeGoogleConnector<TConfig, TProvider>(TProvider? provider)
    : IGoogleConnector<TConfig, TProvider>
    where TProvider : class
{
    public Task<TProvider> Connect(TConfig config, CancellationToken token)
    {
        return Task.FromResult(
            provider ?? throw new AuthenticationRequiredException(provider: "google", teacher: TestProfiles.Owner));
    }
}
