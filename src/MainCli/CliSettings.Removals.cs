using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScheduleLib.Cli;

public static partial class CliSettings
{
    // Operations belong to the CLI envelope; desktop LayerSerializer remains values-only.
    private static JsonObject? ReadOperations(
        JsonNode? node,
        string file,
        SettingsSchema schema,
        IEnumerable<string> teachers)
    {
        if (node is null)
        {
            return null;
        }

        if (node is not JsonObject operations)
        {
            throw new SettingsObjectRequiredException(location: "operations", settingsPath: file);
        }

        CheckKeys(
            operations,
            ["defaults", "profiles"],
            file);
        if (operations.ContainsKey("defaults"))
        {
            ReadActions(operations["defaults"]);
        }

        if (operations["profiles"] is { } profiles)
        {
            if (profiles is not JsonObject map)
            {
                throw new SettingsObjectRequiredException(location: "operations.profiles", settingsPath: file);
            }

            foreach (var entry in map)
            {
                if (!teachers.Contains(entry.Key))
                {
                    throw new UnknownSettingsProfileException(profile: entry.Key, settingsPath: file);
                }

                ReadActions(entry.Value, isProfile: true);
            }
        }
        return operations;

        void ReadActions(JsonNode? actions, bool isProfile = false)
        {
            if (actions is not JsonArray array)
            {
                throw new SettingsOperationsArrayRequiredException(file);
            }

            foreach (var entry in array)
            {
                if (entry is not JsonObject action)
                {
                    throw new SettingsOperationObjectRequiredException(file);
                }

                CheckKeys(
                    action,
                    ["operation", "key", "item"],
                    file);
                ValidateOperation(action, schema);
                if (isProfile
                    && action["key"]!.GetValue<string>()
                        .Split('.')[0]
                    == "ScheduleDerivationConfig")
                {
                    throw new JsonException("ScheduleDerivationConfig is global and cannot be configured per profile.");
                }

                RejectSecrets(action["item"], file);

                var operationsDirectory = Path.GetDirectoryName(Path.GetFullPath(file))!;
                ResolvePaths(action["item"], operationsDirectory);
            }
        }
    }

    private static JsonArray? GetOperations(JsonObject? operations, string? profile)
    {
        var scopedOperations = profile is null ? operations?["defaults"] : operations?["profiles"]?[profile];
        return scopedOperations as JsonArray;
    }

    private static SettingsOperationTarget FindOperationTarget(JsonObject action, SettingsSchema schema)
    {
        var key = action["key"]!.GetValue<string>();
        var operation = action["operation"]!.GetValue<string>();
        var blockName = key.Split('.')[0];
        if (schema.FindBlock(blockName) is not { } block)
        {
            throw new UnsupportedSettingKeyException(key);
        }

        var finder = new SettingsOperationTargetFinder(
            settingKey: key,
            operation: operation,
            json: schema.Json);
        return block.Accept(finder);
    }

    private static void ValidateOperation(JsonObject action, SettingsSchema schema)
    {
        if (action["key"] is not JsonValue keyValue)
        {
            throw new SettingsOperationMembersRequiredException("key");
        }
        if (!keyValue.TryGetValue<string>(out var key))
        {
            throw new SettingsOperationMembersRequiredException("key");
        }
        if (action["operation"] is not JsonValue opValue)
        {
            throw new SettingsOperationMembersRequiredException("operation");
        }
        if (!opValue.TryGetValue<string>(out var operation))
        {
            throw new SettingsOperationMembersRequiredException("operation");
        }

        var target = FindOperationTarget(action, schema);
        var hasItem = action.ContainsKey("item");
        if (!target.Supports(operation: operation, hasItem: hasItem))
        {
            throw new UnsupportedSettingsOperationException(operation: operation, settingKey: key);
        }

        if (hasItem)
        {
            if (action["item"] is not JsonObject item)
            {
                throw new JsonException("item must be a typed JSON object containing the registered key.");
            }

            try
            {
                JsonNode node = item;
                var itemType = target.ItemType!;
                string file = "operation item";
                NormalizeInheritance(
                    node,
                    itemType,
                    schema.Json,
                    file);

                _ = item.Deserialize(itemType, schema.Json)
                    ?? throw new JsonException("item cannot be null.");
            }
            catch (Exception error) when (error is JsonException
                                              or ArgumentException
                                              or NotSupportedException
                                              or InvalidOperationException)
            {
                throw new InvalidTypedSettingsOperationItemException(key, error);
            }
        }
    }

    private static JsonObject CreateOperation(
        string operation,
        string key,
        string? item,
        ResolvedSettings settings)
    {
        var action = new JsonObject
        {
            ["operation"] = operation,
            ["key"] = key,
        };
        if (item is not null)
        {
            using var document = JsonDocument.Parse(item);
            CheckDuplicates(document.RootElement, "item");
            action["item"] = JsonNode.Parse(document.RootElement.GetRawText());
        }
        ValidateOperation(action, settings.Schema);
        RejectSecrets(action["item"], "item");
        return action;
    }

    private static void ValidateRemoval(
        JsonObject action,
        ResolvedSettings settings,
        string file)
    {
        if (action["item"] is not { } storedItem)
        {
            return;
        }

        var item = storedItem.DeepClone();
        var settingsDirectory = Path.GetDirectoryName(file)!;
        ResolvePaths(item, settingsDirectory);
        var target = FindOperationTarget(action, settings.Schema);
        if (!target.HasItem(settings: settings, item: item))
        {
            throw new JsonException("Unknown collection item key; no resolved entry matches --item.");
        }
    }

    private static void ApplyOperation(
        JsonObject envelope,
        string? profile,
        JsonObject action)
    {
        var operations = envelope["operations"] as JsonObject;
        if (operations is null)
        {
            envelope["operations"] = operations = new();
        }

        var target = operations;
        var name = "defaults";
        if (profile is not null)
        {
            if (operations["profiles"] is not JsonObject profiles)
            {
                operations["profiles"] = profiles = new();
            }

            target = profiles;
            name = profile;
        }
        if (target[name] is not JsonArray actions)
        {
            target[name] = actions = new();
        }

        if (!actions.Any(x => JsonNode.DeepEquals(node1: x, node2: action)))
        {
            actions.Add(action.DeepClone());
        }
    }

    private static void RemoveOperations(
        JsonObject envelope,
        string? profile,
        string key,
        bool includeAncestors)
    {
        if (envelope["operations"] is not JsonObject operations
            || GetOperations(operations, profile) is not { } actions)
        {
            return;
        }

        foreach (var action in actions.Cast<JsonObject>()
                     .ToArray())
        {
            bool MatchesRemovedKey()
            {
                var actionKey = action["key"]!.GetValue<string>();
                if (actionKey == key)
                {
                    return true;
                }

                var descendantPrefix = $"{key}.";
                if (actionKey.StartsWith(descendantPrefix, StringComparison.Ordinal))
                {
                    return true;
                }

                if (!includeAncestors)
                {
                    return false;
                }

                var ancestorPrefix = $"{actionKey}.";
                if (key.StartsWith(ancestorPrefix, StringComparison.Ordinal))
                {
                    return true;
                }

                return false;
            }

            if (MatchesRemovedKey())
            {
                actions.Remove(action);
            }
        }
        if (actions.Count == 0)
        {
            if (profile is null)
            {
                operations.Remove("defaults");
            }
            else if (operations["profiles"] is JsonObject profiles)
            {
                profiles.Remove(profile);
                if (profiles.Count == 0)
                {
                    operations.Remove("profiles");
                }
            }
        }
        if (operations.Count == 0)
        {
            envelope.Remove("operations");
        }
    }
}
