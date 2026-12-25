using CommandDotNet;

namespace ScheduleLib.Cli;

public sealed partial class Commands
{
    [Subcommand] public ConfigCommands? Config { get; set; }
}

public sealed class ConfigKeyArguments : IArgumentModel
{
    [Operand(
        "key",
        Description =
            "Registered block name followed by optional camelCase member path, e.g. GoogleCalendarConfig.calendarName.")]
    public string Key { get; set; } = null!;
}

public sealed class ConfigSetArguments : IArgumentModel
{
    [Operand("key", Description = "Registered block and optional camelCase member path.")]
    public string Key { get; set; } = null!;

    [Operand("value", Description = "Typed JSON value, including JSON quotes for strings.")]
    public string Value { get; set; } = null!;
}

public sealed class ConfigScopeArguments : IArgumentModel
{
    [Option("scope", Description = "Required destination: user or project.")]
    public string? Scope { get; set; }
}

public sealed class ConfigItemArguments : IArgumentModel
{
    [Option(
        "item",
        Description =
            "Typed JSON item identifying the registered collection key (for example {\"lessonType\":\"Lab\"}).")]
    public string? Item { get; set; }
}

[Command(
    "config",
    Description = "Inspect or edit layered settings without loading schedule sources or contacting providers.")]
public sealed class ConfigCommands
{
    [Subcommand] public ConfigShowCommand? Show { get; set; }

    [Subcommand] public ConfigGetCommand? Get { get; set; }

    [Subcommand] public ConfigValidateCommand? Validate { get; set; }

    [Subcommand] public ConfigProfilesCommand? Profiles { get; set; }

    [Subcommand] public ConfigSetCommand? Set { get; set; }

    [Subcommand] public ConfigUnsetCommand? Unset { get; set; }

    [Subcommand] public ConfigRemoveCommand? Remove { get; set; }

    [Subcommand] public ConfigClearCommand? Clear { get; set; }
}

[Command(
    "show",
    Description = "Show resolved typed settings and contributing sources; secrets are redacted.")]
public sealed class ConfigShowCommand(ConfigReader reader)
{
    [DefaultCommand]
    public Task<int> Run(
        SettingsArguments settings,
        ConfigOverrideArguments overrides,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        var selection = SettingsSelection.From(settings, overrides);
        return reader.Run(
            new(
                Verb: "show",
                selection,
                output,
                cancellationToken),
            resolved => new
            {
                resolved.ProjectDirectory,
                resolved.Profile,
                Settings = resolved.Inspect(),
            });
    }
}

[Command("get", Description = "Read a resolved setting with its contributing sources.")]
public sealed class ConfigGetCommand(ConfigReader reader)
{
    [DefaultCommand]
    public Task<int> Run(
        ConfigKeyArguments key,
        SettingsArguments settings,
        ConfigOverrideArguments overrides,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        var selection = SettingsSelection.From(settings, overrides);
        return reader.Run(
            new(
                Verb: "get",
                selection,
                output,
                cancellationToken),
            resolved => resolved.Inspect(key.Key));
    }
}

[Command(
    "validate",
    Description = "Validate both files and all profile overlays; no schedule or provider prerequisites are needed.")]
public sealed class ConfigValidateCommand(ConfigReader reader)
{
    [DefaultCommand]
    public Task<int> Run(
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        var selection = SettingsSelection.From(settings);
        return reader.Run(
            new(
                Verb: "validate",
                selection,
                output,
                cancellationToken),
            resolved => new
            {
                Valid = true,
                resolved.ProjectDirectory,
                resolved.Profile,
                resolved.Sources,
            });
    }
}

[Command(
    "profiles",
    Description = "List code-defined teacher profiles; JSON adds overlays to these identities.")]
public sealed class ConfigProfilesCommand(ConfigReader reader)
{
    [DefaultCommand]
    public Task<int> Run(
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        var selection = SettingsSelection.From(settings);
        return reader.Run(
            new(
                Verb: "profiles",
                selection,
                output,
                cancellationToken),
            resolved => resolved.Profiles);
    }
}

[Command(
    "set",
    Description = "Persist a typed JSON override in an explicit scope; optionally overlay an existing teacher.")]
public sealed class ConfigSetCommand(ConfigWriter writer)
{
    [DefaultCommand]
    public Task<int> Run(
        ConfigSetArguments edit,
        ConfigScopeArguments scope,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return writer.Run(new(
            Verb: "set",
            Key: edit.Key,
            Value: edit.Value,
            scope,
            settings,
            output,
            cancellationToken));
    }
}

[Command("unset", Description = "Remove the chosen scope's override and restore inheritance.")]
public sealed class ConfigUnsetCommand(ConfigWriter writer)
{
    [DefaultCommand]
    public Task<int> Run(
        ConfigKeyArguments key,
        ConfigScopeArguments scope,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return writer.Run(new(
            Verb: "unset",
            Key: key.Key,
            Value: null,
            scope,
            settings,
            output,
            cancellationToken));
    }
}

[Command("remove", Description = "Suppress a whole block or a keyed collection item in an explicit scope.")]
public sealed class ConfigRemoveCommand(ConfigWriter writer)
{
    [DefaultCommand]
    public Task<int> Run(
        ConfigKeyArguments key,
        ConfigItemArguments item,
        ConfigScopeArguments scope,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return writer.Run(new(
            Verb: "remove",
            Key: key.Key,
            Value: null,
            scope,
            settings,
            output,
            cancellationToken,
            Item: item.Item));
    }
}

[Command("clear", Description = "Explicitly empty an inherited collection in an explicit scope.")]
public sealed class ConfigClearCommand(ConfigWriter writer)
{
    [DefaultCommand]
    public Task<int> Run(
        ConfigKeyArguments key,
        ConfigScopeArguments scope,
        SettingsArguments settings,
        ResultArguments output,
        CancellationToken cancellationToken = default)
    {
        return writer.Run(new(
            Verb: "clear",
            Key: key.Key,
            Value: null,
            scope,
            settings,
            output,
            cancellationToken));
    }
}
