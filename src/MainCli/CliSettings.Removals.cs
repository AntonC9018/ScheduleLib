using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScheduleLib.Cli;

public static partial class CliSettings
{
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

    private static SettingsOperation ReadOperation(JsonObject action, SettingsSchema schema)
    {
        var key = ReadMember("key");
        var operation = ReadMember("operation");
        JsonObject? item = null;
        if (action.TryGetPropertyValue(propertyName: "item", jsonNode: out var itemNode))
        {
            if (itemNode is not JsonObject itemObject)
            {
                throw new JsonException("item must be a typed JSON object containing the registered key.");
            }
            item = itemObject;
        }

        var blockName = key.Split('.')[0];
        if (schema.FindBlock(blockName) is not { } block)
        {
            throw new UnsupportedSettingKeyException(key);
        }

        var text = new SettingsOperationText(
            Key: key,
            Operation: operation,
            Item: item);
        return block.Accept(new SettingsOperationFactory(text: text, json: schema.Json));

        string ReadMember(string name)
        {
            if (action[name] is not JsonValue node)
            {
                throw new SettingsOperationMembersRequiredException(name);
            }
            if (!node.TryGetValue<string>(out var value))
            {
                throw new SettingsOperationMembersRequiredException(name);
            }
            return value;
        }
    }

    private static void ValidateOperation(JsonObject action, SettingsSchema schema)
    {
        if (ReadOperation(action, schema) is not SettingsItemOperation operation)
        {
            return;
        }

        try
        {
            string file = "operation item";
            NormalizeInheritance(
                operation.Item,
                operation.ItemType,
                schema.Json,
                file);

            _ = operation.Item.Deserialize(operation.ItemType, schema.Json)
                ?? throw new JsonException("item cannot be null.");
        }
        catch (Exception error) when (error is JsonException
                                          or ArgumentException
                                          or NotSupportedException
                                          or InvalidOperationException)
        {
            var key = action["key"]!.GetValue<string>();
            throw new InvalidTypedSettingsOperationItemException(key, error);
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
        var resolvedAction = (JsonObject) action.DeepClone();
        var settingsDirectory = Path.GetDirectoryName(file)!;
        ResolvePaths(resolvedAction["item"], settingsDirectory);
        if (ReadOperation(resolvedAction, settings.Schema) is not SettingsItemOperation operation)
        {
            return;
        }

        if (!operation.FindsItem(settings))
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
