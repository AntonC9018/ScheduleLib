using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.Layers;
using Anton.Utilities.Layers.Json;
using Anton.Utilities.ScopedConfigs;
using Anton.Utilities.Trees;
using CommandDotNet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ScheduleLib.Application.Config;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Parsing;

namespace ScheduleLib.Cli;

public sealed class SettingsArguments : IArgumentModel
{
    [Option(
        "project",
        Description = "Existing project directory; otherwise discover the nearest schedulelib.json upward.")]
    public string? Project { get; set; }

    [Option("profile", Description = "Code-defined teacher identity; user/project settings overlay this teacher.")]
    public string? Profile { get; set; }
}

public sealed class ConfigOverrideArguments : IArgumentModel
{
    [Option(
        "calendar-name",
        Description = "Inspect a typed GoogleCalendarConfig calendar-name override for this invocation.")]
    public string? CalendarName { get; set; }
}

public sealed record SettingsSource(string Name, string? File, IReadOnlyList<string> Keys);

public sealed record SettingsValue(JsonNode? Value, IReadOnlyList<SettingsSource> Sources);

public sealed class ResolvedSettings : IMarkerDataHelper
{
    private readonly IServiceProvider _services;
    private readonly IReadOnlyDictionary<string, NodePath<MutableNode>> _profilePaths;
    private readonly NodePath<MutableNode> _globalPath;
    internal SettingsSchema Schema { get; }

    public TreeBuilder Tree { get; }

    public NodePath<MutableNode> Path { get; }

    public string? ProjectDirectory { get; }

    public string? Profile { get; }

    public IReadOnlyList<string> Profiles { get; }

    public IReadOnlyList<SettingsSource> Sources { get; }

    internal ResolvedSettings(
        TreeBuilder tree,
        IServiceProvider services,
        NodePath<MutableNode> path,
        SettingsSchema schema,
        string? projectDirectory,
        string? profile,
        IReadOnlyList<string> profiles,
        IReadOnlyList<SettingsSource> sources,
        IReadOnlyDictionary<string, NodePath<MutableNode>> profilePaths,
        NodePath<MutableNode> globalPath)
    {
        _services = services;
        Tree = tree;
        Path = path;
        Schema = schema;
        ProjectDirectory = projectDirectory;
        Profile = profile;
        Profiles = profiles;
        Sources = sources;
        _profilePaths = profilePaths;
        _globalPath = globalPath;
    }

    public T? Get<T>(NodeDataKey<T> key) where T : class, INodeData<T> => Path.ConstructValue(key, _services);

    public T? GetGlobal<T>(NodeDataKey<T> key) where T : class, INodeData<T> =>
        _globalPath.ConstructValue(key, _services);

    public static void AddScopeValues(IServiceCollection services)
    {
        services.AddSingleton(_ => SettingsLocations.FromEnvironment());
        services.AddSingleton<SettingsLoader>();
        services.AddSeed<SettingsSelection>();
        services.AddInitialized<ResolvedSettings, ResolvedSettingsInitializer>();
        // The marker helper registered without settings is replaced, not shadowed; the marker
        // seed and the code-defined derivation options give way to values derived from settings.
        services.RemoveAll<IMarkerDataHelper>();
        services.RemoveScopeValue<TeacherLayerConfig>();
        services.AddDerived<TeacherLayerConfig, SettingsTeacherLayerFactory>();
        services.AddDerived<IMarkerDataHelper, SettingsMarkerDataHelperFactory>();
        services.RemoveScopeValue<ScheduleDerivationOptions>();
        services.AddDerived<ScheduleDerivationOptions, SettingsScheduleDerivationFactory>();
    }

    public TeacherLayerConfig CreateTeacherLayer()
    {
        if (Profile is not { } teacher)
        {
            return new();
        }
        return new()
        {
            Name = NameHelper.Parse(teacher),
        };
    }

    public ScheduleDerivationOptions CreateDerivationOptions()
    {
        var autoMerge = GetGlobal(ScheduleDerivationConfig.Key)?.AutoMergeLabSubGroups ?? false;
        return new()
        {
            AutoMergeLabSubGroups = autoMerge,
        };
    }

    MarkerData IMarkerDataHelper.GetMarkerData(IServiceProvider sp) => new(sp.GetRequiredService<TeacherLayerConfig>());

    NodePath<MutableNode>? IMarkerDataHelper.GetCurrentPath(MarkerData data)
    {
        return data.Value is TeacherLayerConfig { Name: { } name }
            ? _profilePaths.GetValueOrDefault(name.ToString())
            : Path;
    }

    public IReadOnlyDictionary<string, SettingsValue> Inspect()
    {
        var values = new SortedDictionary<string, SettingsValue>(StringComparer.Ordinal);
        foreach (var config in ConfigsIn(Path))
        {
            var value = config.Accept(new SettingsValueReader(Path, _services));
            var node = JsonSerializer.SerializeToNode(
                value,
                config.Type,
                Schema.Json);
            var redacted = CliSettings.Redact(node);
            var sources = ContributingSources(config.Key.Value);
            var settingsValue = new SettingsValue(Value: redacted, Sources: sources);
            values.Add(config.Key.Value, settingsValue);
        }
        return values;
    }

    public SettingsValue Inspect(string key)
    {
        var parts = key.Split('.');
        if (!Inspect()
                .TryGetValue(parts[0], out var block))
        {
            throw new UnknownSettingsKeyException(key);
        }

        var value = block.Value;
        foreach (var part in parts.Skip(1))
        {
            if (value is not JsonObject obj || !obj.TryGetPropertyValue(part, out value))
            {
                throw new UnknownSettingsKeyException(key);
            }
        }
        return new(value?.DeepClone(), ContributingSources(key));
    }

    private IReadOnlyList<SettingsSource> ContributingSources(string key)
    {
        return Sources
            .Select(source =>
            {
                return source with
                {
                    Keys = source.Keys.Where(x =>
                        {
                            if (x == key)
                            {
                                return true;
                            }

                            if (x.StartsWith($"{key}.", StringComparison.Ordinal))
                            {
                                return true;
                            }

                            if (key.StartsWith($"{x}.", StringComparison.Ordinal))
                            {
                                return true;
                            }

                            return false;
                        })
                        .Order()
                        .ToArray(),
                };
            })
            .Where(source => source.Keys.Count != 0)
            .ToArray();
    }

    private IEnumerable<NodeDataDescriptor> ConfigsIn(NodePath<MutableNode> path)
    {
        return path.Nodes
            .SelectMany(x => x.ConfigKeys)
            .Distinct()
            .Where(x => x != TeacherLayerConfig.Key)
            .Select(Schema.Configs.Get);
    }

    public void Validate()
    {
        foreach (var path in _profilePaths.Values.Prepend(Path))
        {
            var reader = new SettingsValueReader(path, _services);
            foreach (var config in ConfigsIn(path))
            {
                try
                {
                    if (config.Accept(reader) is LessonChangesConfig lessonChanges)
                    {
                        lessonChanges.Validate();
                    }
                }
                catch (Exception error)
                {
                    throw new SettingsBlockResolutionException(
                        blockKey: config.Key.Value,
                        resolutionMessage: error.Message);
                }
            }
        }
    }

    internal sealed class UnknownSettingsKeyException : JsonException
    {
        internal UnknownSettingsKeyException(string key)
            : base($"Unknown setting key: {key}")
            => Key = key;

        public string Key { get; }
    }

    internal sealed class SettingsBlockResolutionException : JsonException
    {
        internal SettingsBlockResolutionException(string blockKey, string resolutionMessage)
            : base($"Cannot resolve settings block '{blockKey}': {resolutionMessage}")
            => (BlockKey, ResolutionMessage) = (blockKey, resolutionMessage);

        public string BlockKey { get; }

        public string ResolutionMessage { get; }
    }
}

public static partial class CliSettings
{
    public const string FileName = "schedulelib.json";

    public static string UserFile
    {
        get
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ScheduleLib",
                FileName);
        }
    }

    // The tree is only read: the user, project and CLI overlay nodes belong to this load.
    internal static async Task<ResolvedSettings> Load(
        TreeBuilder tree,
        SettingsLocations locations,
        IServiceProvider services,
        SettingsSelection selection,
        CancellationToken cancellationToken,
        SettingsReplacement? replacement = null)
    {
        var project = DiscoverProject(
            explicitProject: selection.ProjectPath,
            invocationDirectory: locations.InvocationDirectory);
        var codeProfiles = tree.GetMarkerNodes()
            .ToDictionary(
                keySelector: x => x.Config.TeacherName.ToString(),
                elementSelector: x => x.Builder.Node,
                StringComparer.Ordinal);
        if (selection.Profile is { } teacher && !codeProfiles.ContainsKey(teacher))
        {
            throw new UnknownCliTeacherProfileException(teacher);
        }

        var json =
            new JsonSerializerOptions(
                services.GetRequiredService<IOptionsMonitor<JsonSerializerOptions>>()
                    .Get(LayerSerializer.OptionsName))
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
                WriteIndented = true,
            };
        json.Converters.Insert(0, new JsonStringEnumConverter(allowIntegerValues: false));
        json.TypeInfoResolver = json.TypeInfoResolver!.WithAddedModifier(WriteUnsetMembers);
        var schema = new SettingsSchema(services.GetRequiredService<NodeDataKeyRegistry>(), json);
        var user = await ReadFile(
            locations.UserFile,
            schema,
            codeProfiles.Keys,
            cancellationToken,
            replacement);
        var local = project is null
            ? null
            : await ReadFile(
                Path.Combine(project, FileName),
                schema,
                codeProfiles.Keys,
                cancellationToken,
                replacement);
        var defaultSources = new List<SettingsSource>
        {
            CodeSource(
                "code defaults",
                tree.BaseNode,
                json),
        };
        var defaultsPath = ImmutableArray.CreateBuilder<MutableNode>();
        defaultsPath.Add(tree.BaseNode);
        AddOverlay(
            defaultsPath,
            defaultSources,
            user,
            "user defaults",
            user?.Defaults);
        AddOverlay(
            defaultsPath,
            defaultSources,
            local,
            "project settings",
            local?.Defaults);
        var profilePaths = new Dictionary<string, NodePath<MutableNode>>(StringComparer.Ordinal);
        var selectedPath = defaultsPath.ToImmutable();
        var selectedSources = defaultSources;
        foreach (var coded in codeProfiles)
        {
            var profileName = coded.Key;
            var profileNode = coded.Value;
            var path = defaultsPath.ToImmutable()
                .ToBuilder();
            var sources = new List<SettingsSource>(defaultSources);
            path.Add(profileNode);
            var codeProfileSource = CodeSource(
                $"code profile: {profileName}",
                profileNode,
                json);
            sources.Add(codeProfileSource);
            AddOverlay(
                path,
                sources,
                user,
                name: $"user profile: {profileName}",
                user?.Profiles.GetValueOrDefault(profileName),
                profile: profileName);
            AddOverlay(
                path,
                sources,
                local,
                name: $"project profile: {profileName}",
                local?.Profiles.GetValueOrDefault(profileName),
                profile: profileName);
            AddCli(path, sources);
            profilePaths.Add(profileName, new(path.ToImmutable()));
            if (selection.Profile == profileName)
            {
                selectedPath = path.ToImmutable();
                selectedSources = sources;
            }
        }
        if (selection.Profile is null)
        {
            var path = selectedPath.ToBuilder();
            AddCli(path, selectedSources);
            selectedPath = path.ToImmutable();
        }
        var settingsPath = new NodePath<MutableNode>(selectedPath);
        var globalPath = new NodePath<MutableNode>(defaultsPath.ToImmutable());
        var resolved = new ResolvedSettings(
            tree,
            services,
            path: settingsPath,
            schema,
            projectDirectory: project,
            profile: selection.Profile,
            codeProfiles.Keys.Order()
                .ToArray(),
            selectedSources,
            profilePaths,
            globalPath: globalPath);
        resolved.Validate();
        return resolved;

        void AddOverlay(
            ImmutableArray<MutableNode>.Builder path,
            List<SettingsSource> sources,
            SettingsFile? file,
            string name,
            JsonObject? values,
            string? profile = null)
        {
            if (file is null)
            {
                return;
            }

            var actions = GetOperations(file.Operations, profile);

            if (values is null && actions is null)
            {
                return;
            }

            var node = new MutableNode();
            path.Add(node);
            foreach (var setting in values ?? new JsonObject())
            {
                var config = schema.Configs.Get(new(setting.Key));
                if (setting.Value?.Deserialize(config.Type, json) is { } value)
                {
                    config.Accept(new SettingsValueWriter(node, value));
                }
            }
            if (actions is not null)
            {
                foreach (var action in actions.Cast<JsonObject>())
                {
                    FindOperationTarget(action, schema)
                        .AddOperation(
                            node: node,
                            operation: action["operation"]!.GetValue<string>(),
                            item: action["item"]);
                }
            }

            var leafKeys = LeafKeys(values);
            var actionKeys = actions?.Cast<JsonObject>()
                    .Select(x => x["key"]!.GetValue<string>())
                ?? [];
            sources.Add(new(
                Name: name,
                File: file.Path,
                leafKeys.Concat(actionKeys)
                    .ToArray()));
        }

        void AddCli(ImmutableArray<MutableNode>.Builder path, List<SettingsSource> sources)
        {
            if (selection.CalendarName is not { } calendar)
            {
                return;
            }

            var node = new MutableNode();
            _ = new NodeBuilder(node)
                .GoogleCalendar()
                .ConfigureValue(x =>
                {
                    x.CalendarName = calendar;
                });
            path.Add(node);
            sources.Add(new(
                Name: "CLI arguments",
                File: null,
                ["GoogleCalendarConfig.calendarName"]));
        }
    }

    // Saved configs leave out what they don't set, but inspecting a setting has to tell unset from unknown.
    private static void WriteUnsetMembers(JsonTypeInfo type)
    {
        foreach (var property in type.Properties)
        {
            property.ShouldSerialize = null;
        }
    }

    public static string? DiscoverProject(string? explicitProject, string invocationDirectory)
    {
        if (explicitProject is { } selected)
        {
            string full;
            try
            {
                full = Path.GetFullPath(path: selected, basePath: invocationDirectory);
            }
            catch (ArgumentException)
            {
                throw new InvalidProjectDirectoryPathException(selected);
            }
            if (!Directory.Exists(full))
            {
                throw new ProjectDirectoryNotFoundException(full);
            }

            return full;
        }
        for (var directory = new DirectoryInfo(invocationDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            string settingsPath = Path.Combine(directory.FullName, FileName);
            if (File.Exists(settingsPath))
            {
                return directory.FullName;
            }
        }

        return null;
    }

    private sealed record SettingsFile(
        string Path,
        JsonObject? Defaults,
        Dictionary<string, JsonObject?> Profiles,
        JsonObject? Operations);

    private static async Task<SettingsFile?> ReadFile(
        string path,
        SettingsSchema schema,
        IEnumerable<string> teachers,
        CancellationToken cancellationToken,
        SettingsReplacement? replacement)
    {
        if (replacement is { } candidate && Path.GetFullPath(path) == candidate.Path)
        {
            return ReadEnvelope(
                (JsonObject) candidate.Envelope.DeepClone(),
                path,
                schema,
                teachers);
        }

        if (!File.Exists(path))
        {
            return null;
        }

        await using var input = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete,
            bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        JsonNode? node;
        try
        {
            using var document = await JsonDocument.ParseAsync(input, cancellationToken: cancellationToken);
            CheckDuplicates(document.RootElement, path);
            node = JsonNode.Parse(document.RootElement.GetRawText());
        }
        catch (JsonException e)
        {
            throw new InvalidSettingsJsonException(settingsPath: path, parserMessage: e.Message);
        }
        return ReadEnvelope(
            node,
            path,
            schema,
            teachers);
    }

    private static SettingsFile ReadEnvelope(
        JsonNode? node,
        string path,
        SettingsSchema schema,
        IEnumerable<string> teachers)
    {
        if (node is not JsonObject envelope)
        {
            throw new ExpectedSettingsObjectException(path);
        }

        CheckKeys(
            envelope,
            ["schemaVersion", "defaults", "profiles", "operations"],
            path);
        if (envelope["schemaVersion"] is not JsonValue version)
        {
            throw new UnsupportedSettingsSchemaVersionException(path);
        }

        if (!version.TryGetValue<int>(out var schemaVersion))
        {
            throw new UnsupportedSettingsSchemaVersionException(path);
        }

        if (schemaVersion != 1)
        {
            throw new UnsupportedSettingsSchemaVersionException(path);
        }

        var defaults = ReadBlock(envelope["defaults"], "defaults");
        var profiles = new Dictionary<string, JsonObject?>(StringComparer.Ordinal);
        if (envelope["profiles"] is { } profileNode)
        {
            if (profileNode is not JsonObject map)
            {
                throw new SettingsObjectRequiredException(location: "profiles", settingsPath: path);
            }

            foreach (var entry in map)
            {
                if (!teachers.Contains(entry.Key))
                {
                    throw new UnknownSettingsProfileException(profile: entry.Key, settingsPath: path);
                }

                var profileBlock = ReadBlock(entry.Value, $"profiles.{entry.Key}");
                profiles.Add(entry.Key, profileBlock);
            }
        }
        var operations = ReadOperations(
            envelope["operations"],
            path,
            schema,
            teachers);
        return new(
            Path.GetFullPath(path),
            Defaults: defaults,
            profiles,
            Operations: operations);

        JsonObject? ReadBlock(JsonNode? block, string location)
        {
            if (block is null)
            {
                return null;
            }

            if (block is not JsonObject values)
            {
                throw new SettingsObjectRequiredException(location: location, settingsPath: path);
            }

            foreach (var setting in values)
            {
                if (location.StartsWith("profiles.", StringComparison.Ordinal))
                {
                    if (setting.Key == "ScheduleDerivationConfig")
                    {
                        throw new JsonException(
                            "ScheduleDerivationConfig is global and cannot be configured per profile.");
                    }
                }

                if (schema.FindBlock(setting.Key) is not { } config)
                {
                    throw new UnsupportedSettingsBlockException(blockKey: setting.Key, settingsPath: path);
                }

                RejectSecrets(setting.Value, path);
                NormalizeInheritance(
                    setting.Value,
                    config.Type,
                    schema.Json,
                    path);

                var settingsDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
                ResolvePaths(setting.Value, settingsDirectory);
                // Separate CLI options; the desktop serializer's format and options remain unchanged.
                try
                {
                    _ = setting.Value?.Deserialize(config.Type, schema.Json);
                }
                catch (Exception e) when (e is JsonException
                                              or ArgumentException
                                              or NotSupportedException
                                              or InvalidOperationException)
                {
                    throw new InvalidSettingsBlockValueException(
                        location: location,
                        settingKey: setting.Key,
                        settingsPath: path,
                        errorMessage: e.Message);
                }
            }
            return values;
        }
    }

    private static void CheckDuplicates(JsonElement value, string file)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new DuplicateSettingsKeyException(key: property.Name, settingsPath: file);
                }

                CheckDuplicates(property.Value, file);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                CheckDuplicates(item, file);
            }
        }
    }

    private static void CheckKeys(
        JsonObject value,
        string[] allowed,
        string path)
    {
        foreach (var key in value.Select(x => x.Key))
        {
            if (!allowed.Contains(key))
            {
                throw new UnsupportedSettingsKeyInFileException(key: key, settingsPath: path);
            }
        }
    }

    private static void RejectSecrets(JsonNode? node, string file)
    {
        if (node is JsonObject obj)
        {
            foreach (var entry in obj)
            {
                if (IsSecret(entry.Key))
                {
                    throw new InlineSettingsSecretsUnsupportedException(file);
                }

                if (entry.Key == "$type"
                    && entry.Value?.ToString() is "ValueCredentialsSource" or "ManualGoogleApiKeysSource")
                {
                    throw new InlineSettingsSecretsUnsupportedException(file);
                }

                RejectSecrets(entry.Value, file);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                RejectSecrets(item, file);
            }
        }
    }

    private static void NormalizeInheritance(
        JsonNode? node,
        Type type,
        JsonSerializerOptions json,
        string file)
    {
        if (node is JsonArray array && type.IsGenericType)
        {
            foreach (var item in array)
            {
                if (item is null)
                {
                    throw new NullSettingsCollectionEntryException(file);
                }

                var elementType = type.GetGenericArguments()[0];
                NormalizeInheritance(
                    item,
                    elementType,
                    json,
                    file);
            }
            return;
        }
        if (node is not JsonObject obj)
        {
            return;
        }

        var info = json.GetTypeInfo(type);
        if (info.PolymorphismOptions is { } polymorphism && obj["$type"] is { } discriminator)
        {
            var derived =
                polymorphism.DerivedTypes.FirstOrDefault(x =>
                    x.TypeDiscriminator?.ToString() == discriminator.ToString());
            if (derived.DerivedType is not null)
            {
                info = json.GetTypeInfo(derived.DerivedType);
            }
        }
        if (info.Kind != JsonTypeInfoKind.Object)
        {
            return; // Custom converters validate their own representation.
        }

        foreach (var entry in obj.ToArray())
        {
            if (entry.Key == "$type")
            {
                continue;
            }

            var property = info.Properties.FirstOrDefault(x => x.Name == entry.Key);
            if (property is null)
            {
                throw new UnsupportedSettingsMemberException(memberName: entry.Key, settingsPath: file);
            }

            if (entry.Value is null)
            {
                obj.Remove(entry.Key);
            }
            else
            {
                NormalizeInheritance(
                    entry.Value,
                    property.PropertyType,
                    json,
                    file);
            }
        }
    }

    private static void ResolvePaths(JsonNode? node, string directory)
    {
        if (node is JsonObject obj)
        {
            foreach (var entry in obj.ToArray())
            {
                if (entry.Key is "credentialsPath" or "filePath" or "path"
                    && entry.Value is JsonValue value
                    && value.TryGetValue<string>(out var path))
                {
                    try
                    {
                        obj[entry.Key] = Path.GetFullPath(path: path, basePath: directory);
                    }
                    catch (ArgumentException)
                    {
                        throw new InvalidSettingsPathMemberException(entry.Key);
                    }
                }
                else
                {
                    ResolvePaths(entry.Value, directory);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                ResolvePaths(item, directory);
            }
        }
    }

    private static SettingsSource CodeSource(
        string name,
        MutableNode node,
        JsonSerializerOptions json)
    {
        var keys = new List<string>();
        foreach (var config in node.Configs.Where(x => x.Key != TeacherLayerConfig.Key))
        {
            var value = config.GetUntypedValue();
            if (value is null)
            {
                keys.Add(config.Key.Value); // Includes code-defined block removals.
            }
            else
            {
                var serialized = JsonSerializer.SerializeToNode(
                    value,
                    value.GetType(),
                    json);
                var leaves = LeafKeys(serialized, config.Key.Value).ToArray();
                var configKeys = leaves.Length == 0 ? [config.Key.Value] : leaves;
                keys.AddRange(configKeys);
            }
        }
        return new(
            Name: name,
            File: null,
            keys);
    }

    private static IEnumerable<string> LeafKeys(JsonNode? node, string prefix = "")
    {
        if (node is null)
        {
            yield break;
        }

        if (node is JsonObject obj)
        {
            foreach (var entry in obj)
            {
                var childPrefix = prefix.Length == 0 ? entry.Key : $"{prefix}.{entry.Key}";
                foreach (var key in LeafKeys(entry.Value, childPrefix))
                {
                    yield return key;
                }
            }
        }
        else
        {
            yield return prefix;
        }
    }

    private static bool IsSecret(string key)
    {
        if (key.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (key.Contains("secret", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (key.Contains("token", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (key.Equals("apiKey", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (key.Equals("accessKey", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    internal static JsonNode? Redact(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var entry in obj.ToArray())
            {
                if (IsSecret(entry.Key))
                {
                    obj[entry.Key] = "[redacted]";
                }
                else
                {
                    Redact(entry.Value);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                Redact(item);
            }
        }

        return node;
    }

    internal sealed class UnknownCliTeacherProfileException : JsonException
    {
        internal UnknownCliTeacherProfileException(string profile)
            : base($"Unknown teacher profile '{profile}'. Use config profiles to list supported teachers.")
            => Profile = profile;

        public string Profile { get; }
    }

    internal sealed class InvalidProjectDirectoryPathException : JsonException
    {
        internal InvalidProjectDirectoryPathException(string projectPath)
            : base("Invalid project directory path.")
            => ProjectPath = projectPath;

        public string ProjectPath { get; }
    }

    internal sealed class ProjectDirectoryNotFoundException : DirectoryNotFoundException
    {
        internal ProjectDirectoryNotFoundException(string projectPath)
            : base($"Project directory does not exist: {projectPath}")
            => ProjectPath = projectPath;

        public string ProjectPath { get; }
    }

    internal sealed class InvalidSettingsJsonException : JsonException
    {
        internal InvalidSettingsJsonException(string settingsPath, string parserMessage)
            : base($"Invalid settings JSON in {settingsPath}: {parserMessage}")
            => (SettingsPath, ParserMessage) = (settingsPath, parserMessage);

        public string SettingsPath { get; }

        public string ParserMessage { get; }
    }

    internal sealed class ExpectedSettingsObjectException : JsonException
    {
        internal ExpectedSettingsObjectException(string settingsPath)
            : base($"Expected settings object in {settingsPath}.")
            => SettingsPath = settingsPath;

        public string SettingsPath { get; }
    }

    internal sealed class UnsupportedSettingsSchemaVersionException : JsonException
    {
        internal UnsupportedSettingsSchemaVersionException(string settingsPath)
            : base($"Unsupported or missing schemaVersion in {settingsPath}; expected 1.")
            => SettingsPath = settingsPath;

        public string SettingsPath { get; }
    }

    internal sealed class SettingsObjectRequiredException : JsonException
    {
        internal SettingsObjectRequiredException(string location, string settingsPath)
            : base($"{location} must be an object in {settingsPath}.")
            => (Location, SettingsPath) = (location, settingsPath);

        public string Location { get; }

        public string SettingsPath { get; }
    }

    internal sealed class UnknownSettingsProfileException : JsonException
    {
        internal UnknownSettingsProfileException(string profile, string settingsPath)
            : base($"Unknown teacher profile '{profile}' in {settingsPath}.")
            => (Profile, SettingsPath) = (profile, settingsPath);

        public string Profile { get; }

        public string SettingsPath { get; }
    }


    internal sealed class UnsupportedSettingsBlockException : JsonException
    {
        internal UnsupportedSettingsBlockException(string blockKey, string settingsPath)
            : base($"Unsupported settings block '{blockKey}' in {settingsPath}.")
            => (BlockKey, SettingsPath) = (blockKey, settingsPath);

        public string BlockKey { get; }

        public string SettingsPath { get; }
    }

    internal sealed class InvalidSettingsBlockValueException : JsonException
    {
        internal InvalidSettingsBlockValueException(
            string location,
            string settingKey,
            string settingsPath,
            string errorMessage)
            : base($"Invalid {location}.{settingKey} in {settingsPath}: {errorMessage}")
        {
            (Location, SettingKey, SettingsPath, ErrorMessage) =
                (location, settingKey, settingsPath, errorMessage);
        }

        public string Location { get; }

        public string SettingKey { get; }

        public string SettingsPath { get; }

        public string ErrorMessage { get; }
    }

    internal sealed class DuplicateSettingsKeyException : JsonException
    {
        internal DuplicateSettingsKeyException(string key, string settingsPath)
            : base($"Duplicate settings key '{key}' in {settingsPath}.")
            => (Key, SettingsPath) = (key, settingsPath);

        public string Key { get; }

        public string SettingsPath { get; }
    }

    internal sealed class UnsupportedSettingsKeyInFileException : JsonException
    {
        internal UnsupportedSettingsKeyInFileException(string key, string settingsPath)
            : base($"Unsupported settings key '{key}' in {settingsPath}.")
            => (Key, SettingsPath) = (key, settingsPath);

        public string Key { get; }

        public string SettingsPath { get; }
    }

    internal sealed class InlineSettingsSecretsUnsupportedException : JsonException
    {
        internal InlineSettingsSecretsUnsupportedException(string sourcePath)
            : base(
                $"Inline secrets are unsupported in settings file {sourcePath}; reference the existing credential configuration instead.")
            => SourcePath = sourcePath;

        public string SourcePath { get; }
    }

    internal sealed class NullSettingsCollectionEntryException : JsonException
    {
        internal NullSettingsCollectionEntryException(string settingsPath)
            : base($"Null collection entries are unsupported in {settingsPath}.")
            => SettingsPath = settingsPath;

        public string SettingsPath { get; }
    }

    internal sealed class UnsupportedSettingsMemberException : JsonException
    {
        internal UnsupportedSettingsMemberException(string memberName, string settingsPath)
            : base($"Unsupported settings member '{memberName}' in {settingsPath}.")
            => (MemberName, SettingsPath) = (memberName, settingsPath);

        public string MemberName { get; }

        public string SettingsPath { get; }
    }

    internal sealed class InvalidSettingsPathMemberException : JsonException
    {
        internal InvalidSettingsPathMemberException(string memberName)
            : base($"Invalid settings path for '{memberName}'.")
            => MemberName = memberName;

        public string MemberName { get; }
    }

    internal sealed class SettingsOperationsArrayRequiredException : JsonException
    {
        internal SettingsOperationsArrayRequiredException(string settingsPath)
            : base($"Operations must be an array in {settingsPath}.")
            => SettingsPath = settingsPath;

        public string SettingsPath { get; }
    }

    internal sealed class SettingsOperationObjectRequiredException : JsonException
    {
        internal SettingsOperationObjectRequiredException(string settingsPath)
            : base($"Expected operation object in {settingsPath}.")
            => SettingsPath = settingsPath;

        public string SettingsPath { get; }
    }

    internal sealed class UnsupportedSettingKeyException : JsonException
    {
        internal UnsupportedSettingKeyException(string key)
            : base($"Unsupported setting key: {key}")
            => Key = key;

        public string Key { get; }
    }

    internal sealed class UnsupportedOperationKeyException : JsonException
    {
        internal UnsupportedOperationKeyException(string key)
            : base($"Unsupported operation key: {key}")
            => Key = key;

        public string Key { get; }
    }

    internal sealed class SettingsOperationMembersRequiredException : JsonException
    {
        internal SettingsOperationMembersRequiredException(string memberName)
            : base("Operation requires string key and operation members.")
            => MemberName = memberName;

        public string MemberName { get; }
    }

    internal sealed class UnsupportedSettingsOperationException : JsonException
    {
        internal UnsupportedSettingsOperationException(string operation, string settingKey)
            : base(
                $"Unsupported {operation} operation for {settingKey}; remove accepts a block or collection --item, clear accepts a collection.")
            => (Operation, SettingKey) = (operation, settingKey);

        public string Operation { get; }

        public string SettingKey { get; }
    }


    internal sealed class InvalidTypedSettingsOperationItemException : JsonException
    {
        internal InvalidTypedSettingsOperationItemException(string settingKey, Exception innerException)
            : base(
                $"Invalid typed item for {settingKey}; include its registered identity and any required $type discriminator.",
                innerException)
            => SettingKey = settingKey;

        public string SettingKey { get; }
    }


    internal sealed class InvalidSettingsScopeException : ArgumentException
    {
        internal InvalidSettingsScopeException(SettingsScope scope)
            : base("Scope must be user or project.")
            => Scope = scope;

        public SettingsScope Scope { get; }
    }

    internal sealed class SettingsMemberIsNotObjectException : JsonException
    {
        internal SettingsMemberIsNotObjectException(string settingKey)
            : base($"Cannot edit member beneath a non-object setting: {settingKey}")
            => SettingKey = settingKey;

        public string SettingKey { get; }
    }
}
