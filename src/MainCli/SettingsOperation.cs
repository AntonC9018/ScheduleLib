using System.Text.Json;
using System.Text.Json.Nodes;
using Anton.Utilities.BasicOperations;
using Anton.Utilities.Layers;

namespace ScheduleLib.Cli;

/// <summary>A change that a settings file makes to a config, or to a list inside one.</summary>
internal abstract class SettingsOperation
{
    public abstract void AddTo(MutableNode node);
}

/// <summary>A change to the list item that has the same key as the given one.</summary>
internal abstract class SettingsItemOperation(JsonObject item) : SettingsOperation
{
    public JsonObject Item { get; } = item;
    public abstract Type ItemType { get; }

    public abstract bool FindsItem(ResolvedSettings settings);
}

internal sealed class RemoveConfigOperation<T> : SettingsOperation
    where T : class, INodeData<T>
{
    public override void AddTo(MutableNode node)
    {
        node.Builder<T>()
            .Remove();
    }
}

internal sealed class ResetConfigOperation<T> : SettingsOperation
    where T : class, INodeData<T>
{
    public override void AddTo(MutableNode node)
    {
        node.Builder<T>()
            .Reset();
    }
}

internal sealed class ClearListOperation<T, TItem>(ListProperty<T, TItem> list) : SettingsOperation
    where T : class, INodeData<T>
{
    public override void AddTo(MutableNode node)
    {
        node.Builder<T>()
            .Clear(list);
    }
}

internal sealed class RemoveListItemOperation<T, TItem>(
    ListProperty<T, TItem> list,
    JsonObject item,
    JsonSerializerOptions json) : SettingsItemOperation(item)
    where T : class, INodeData<T>
{
    public override Type ItemType => typeof(TItem);

    public override void AddTo(MutableNode node)
    {
        var value = ReadItem();
        node.Builder<T>()
            .RemoveItem(list: list, item: value);
    }

    public override bool FindsItem(ResolvedSettings settings)
    {
        if (settings.Get(T.Key) is not { } config)
        {
            return false;
        }

        if (list.Get(config) is not { } items)
        {
            return false;
        }

        var value = ReadItem();
        bool ret = items.Contains(value: value, comparer: list.Operations.Comparer);
        return ret;
    }

    private TItem ReadItem()
    {
        if (Item.Deserialize<TItem>(json) is { } ret)
        {
            return ret;
        }

        throw new JsonException("item cannot be null.");
    }
}

/// <summary>An operation the way a settings file writes it.</summary>
internal sealed record SettingsOperationText(string Key, string Operation, JsonObject? Item)
{
    public CliSettings.UnsupportedSettingsOperationException Unsupported() =>
        new(operation: Operation, settingKey: Key);
}

/// <summary>Finds the config or the list that the key names, and what the operation does to it.</summary>
internal sealed class SettingsOperationFactory(SettingsOperationText text, JsonSerializerOptions json)
    : INodeDataVisitor<SettingsOperation>
{
    public SettingsOperation Visit<T>(NodeDataKey<T> key) where T : class, INodeData<T>
    {
        if (text.Key == key.Value.Value)
        {
            return (text.Operation, text.Item) switch
            {
                ("remove", null) => new RemoveConfigOperation<T>(),
                ("reset", null) => new ResetConfigOperation<T>(),
                _ => throw text.Unsupported(),
            };
        }

        var path = text.Key[(key.Value.Value.Length + 1)..];
        var property = T.Operations.Properties.Find(path: path, comparison: StringComparison.OrdinalIgnoreCase);
        if (property is null || JsonPath(property.Path) != path)
        {
            throw new CliSettings.UnsupportedOperationKeyException(text.Key);
        }

        return property.Accept(new PropertyVisitor<T>(text: text, json: json));
    }

    private string JsonPath(PropertyPath path)
    {
        var names = path.ToString()
            .Split('.')
            .Select(json.PropertyNamingPolicy!.ConvertName);
        return string.Join(separator: '.', values: names);
    }

    private sealed class PropertyVisitor<T>(SettingsOperationText text, JsonSerializerOptions json)
        : IPropertyVisitor<T, SettingsOperation>
        where T : class, INodeData<T>
    {
        public SettingsOperation Visit<TValue>(Property<T, TValue> property) => throw text.Unsupported();

        public SettingsOperation VisitList<TItem>(ListProperty<T, TItem> property)
        {
            return (text.Operation, text.Item) switch
            {
                ("remove", { } item) => new RemoveListItemOperation<T, TItem>(
                    list: property,
                    item: item,
                    json: json),
                ("clear", null) => new ClearListOperation<T, TItem>(property),
                _ => throw text.Unsupported(),
            };
        }
    }
}
