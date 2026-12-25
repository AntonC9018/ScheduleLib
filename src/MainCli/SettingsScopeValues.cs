using System.Text.Json.Nodes;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.Layers;
using Anton.Utilities.ScopedConfigs;
using ScheduleLib.Application.Config;

namespace ScheduleLib.Cli;

public sealed record SettingsSelection(string? ProjectPath = null, string? Profile = null, string? CalendarName = null)
{
    public static SettingsSelection From(SettingsArguments? settings, ConfigOverrideArguments? overrides = null)
    {
        return new(
            ProjectPath: settings?.Project,
            Profile: settings?.Profile,
            CalendarName: overrides?.CalendarName);
    }
}

/// <summary>Where settings files are looked up; both paths are absolute.</summary>
public sealed record SettingsLocations(string InvocationDirectory, string UserFile)
{
    public string InvocationDirectory { get; } = Path.GetFullPath(InvocationDirectory);

    // Without a home configuration folder the system reports an empty path, which makes this one relative.
    public string UserFile { get; } = Path.GetFullPath(
        path: UserFile,
        basePath: Path.GetFullPath(InvocationDirectory));

    public static SettingsLocations FromEnvironment()
    {
        return new(
            InvocationDirectory: Environment.CurrentDirectory,
            UserFile: CliSettings.UserFile);
    }
}

/// <summary>Content that stands in for a settings file, to resolve an edit before it is saved.</summary>
internal readonly record struct SettingsReplacement(string Path, JsonObject Envelope);

// The host populates the tree once, before the command is created; each load only overlays its own nodes.
public sealed class SettingsLoader(TreeBuilder tree, SettingsLocations locations, IServiceProvider services)
{
    public SettingsLocations Locations { get; } = locations;

    public Task<ResolvedSettings> Load(SettingsSelection selection, CancellationToken cancellationToken)
    {
        return Load(
            selection,
            cancellationToken,
            replacement: null);
    }

    internal Task<ResolvedSettings> Load(
        SettingsSelection selection,
        CancellationToken cancellationToken,
        SettingsReplacement? replacement)
    {
        return CliSettings.Load(
            tree,
            Locations,
            services,
            selection,
            cancellationToken,
            replacement);
    }
}

public sealed class SettingsEditor(SettingsLoader loader)
{
    public Task<SettingsEdit> Edit(SettingsEditRequest request, CancellationToken cancellationToken)
    {
        return CliSettings.Edit(
            loader,
            request,
            cancellationToken);
    }
}

public sealed class ResolvedSettingsInitializer(SettingsSelection selection, SettingsLoader loader)
    : IInitializer<ResolvedSettings>
{
    public async ValueTask<ResolvedSettings> InitializeAsync(CancellationToken cancellationToken) =>
        await loader.Load(selection, cancellationToken);
}

public sealed class SettingsTeacherLayerFactory(ResolvedSettings settings) : IFactory<TeacherLayerConfig>
{
    public TeacherLayerConfig Create() => settings.CreateTeacherLayer();
}

public sealed class SettingsMarkerDataHelperFactory(ResolvedSettings settings) : IFactory<IMarkerDataHelper>
{
    public IMarkerDataHelper Create() => settings;
}

public sealed class SettingsScheduleDerivationFactory(ResolvedSettings settings) : IFactory<ScheduleDerivationOptions>
{
    public ScheduleDerivationOptions Create() => settings.CreateDerivationOptions();
}
