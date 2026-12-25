using System.Text.Json;
using System.Text.Json.Nodes;
using Anton.Utilities.BasicOperations;
using Anton.Utilities.Layers;

namespace ScheduleLib.Cli;

/// <summary>A config, or a list inside one, that the operations of a settings file can change.</summary>
internal abstract class SettingsOperationTarget
{
    /// <summary>The type of the items, when the target is a list.</summary>
    public abstract Type? ItemType { get; }

    public abstract bool Supports(string operation, bool hasItem);

    public abstract void AddOperation(
        MutableNode node,
        string operation,
        JsonNode? item);

    public abstract bool HasItem(ResolvedSettings settings, JsonNode item);
}

internal sealed class ConfigOperationTarget<T> : SettingsOperationTarget
    where T : class, INodeData<T>
{
    public override Type? ItemType => null;

    public override bool Supports(string operation, bool hasItem) => !hasItem && operation is "remove" or "reset";

    public override void AddOperation(
        MutableNode node,
        string operation,
        JsonNode? item)
    {
        var builder = node.Builder<T>();
        if (operation == "remove")
        {
            builder.Remove();
        }
        else
        {
            builder.Reset();
        }
    }

    public override bool HasItem(ResolvedSettings settings, JsonNode item) => false;
}

internal sealed class ListOperationTarget<T, TItem>(ListProperty<T, TItem> list, JsonSerializerOptions json)
    : SettingsOperationTarget
    where T : class, INodeData<T>
{
    public override Type ItemType => typeof(TItem);

    public override bool Supports(string operation, bool hasItem)
    {
        return operation switch
        {
            "remove" => hasItem,
            "clear" => !hasItem,
            _ => false,
        };
    }

    public override void AddOperation(
        MutableNode node,
        string operation,
        JsonNode? item)
    {
        var builder = node.Builder<T>();
        if (operation == "clear")
        {
            builder.Clear(list);
        }
        else
        {
            builder.RemoveItem(list: list, item: Read(item!));
        }
    }

    public override bool HasItem(ResolvedSettings settings, JsonNode item)
    {
        if (settings.Get(T.Key) is not { } config)
        {
            return false;
        }

        if (list.Get(config) is not { } items)
        {
            return false;
        }

        return items.Contains(value: Read(item), comparer: list.Operations.Comparer);
    }

    private TItem Read(JsonNode item) => item.Deserialize<TItem>(json)!;
}

/// <summary>Finds what the key of an operation names.</summary>
internal sealed class SettingsOperationTargetFinder(string settingKey, string operation, JsonSerializerOptions json)
    : INodeDataVisitor<SettingsOperationTarget>
{
    public SettingsOperationTarget Visit<T>(NodeDataKey<T> key) where T : class, INodeData<T>
    {
        if (settingKey == key.Value.Value)
        {
            return new ConfigOperationTarget<T>();
        }

        var path = settingKey[(key.Value.Value.Length + 1)..];
        var property = T.Operations.Properties.Find(path: path, comparison: StringComparison.OrdinalIgnoreCase);
        if (property is null || JsonPath(property.Path) != path)
        {
            throw new CliSettings.UnsupportedOperationKeyException(settingKey);
        }

        if (property.Accept(new ListFinder<T>(json)) is not { } target)
        {
            throw new CliSettings.UnsupportedSettingsOperationException(
                operation: operation,
                settingKey: settingKey);
        }

        return target;
    }

    private string JsonPath(PropertyPath path)
    {
        var names = path.ToString()
            .Split('.')
            .Select(json.PropertyNamingPolicy!.ConvertName);
        return string.Join(separator: '.', values: names);
    }

    private sealed class ListFinder<T>(JsonSerializerOptions json) : IPropertyVisitor<T, SettingsOperationTarget?>
        where T : class, INodeData<T>
    {
        public SettingsOperationTarget? Visit<TValue>(Property<T, TValue> property) => null;

        public SettingsOperationTarget VisitList<TItem>(ListProperty<T, TItem> property) =>
            new ListOperationTarget<T, TItem>(list: property, json: json);
    }
}
