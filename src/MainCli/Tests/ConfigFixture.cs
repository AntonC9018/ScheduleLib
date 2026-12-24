using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib.Cli;

/// <summary>Runs the config commands.</summary>
internal sealed class ConfigFixture : CliFixture
{
    public Task<int> Run(string verb, params IArgumentModel[] arguments)
    {
        return RunCommand(
            ["config", verb],
            CancellationToken.None,
            arguments);
    }
}

/// <summary>Resolves and edits the settings found from given locations, as a command there would.</summary>
internal sealed class SettingsHost : IDisposable
{
    private readonly ServiceProvider _services;

    public SettingsHost(SettingsLocations locations)
    {
        _services = CliTestHost.CreateServices(services => services.AddSingleton(locations));
        Editor = _services.GetRequiredService<SettingsEditor>();
    }

    public SettingsEditor Editor { get; }

    public Task<ResolvedSettings> Load(
        SettingsArguments arguments,
        ConfigOverrideArguments? overrides = null,
        CancellationToken cancellationToken = default)
    {
        var loader = _services.GetRequiredService<SettingsLoader>();
        return loader.Load(SettingsSelection.From(arguments, overrides), cancellationToken);
    }

    /// <summary>A scope like the one a command opens for the same arguments.</summary>
    public ValueTask<PlannedScope<THandler>> OpenScope<THandler>(SettingsArguments arguments)
        where THandler : class
    {
        return _services.OpenScopeAsync<THandler>(
            inputs => inputs.Add(SettingsSelection.From(arguments)),
            CancellationToken.None);
    }

    public void Dispose() => _services.Dispose();
}
