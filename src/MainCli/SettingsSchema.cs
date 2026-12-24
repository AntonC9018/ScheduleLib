using System.Text.Json;
using Anton.Utilities.LayeredData;
using Anton.Utilities.LayeredData.TreeEnumeration;

namespace ScheduleLib.Cli;

/// <summary>What settings files may configure, and how it is written as JSON.</summary>
internal sealed record SettingsSchema(NodeDataKeyRegistry Configs, JsonSerializerOptions Json)
{
    private static readonly HashSet<string> SupportedBlocks = new(StringComparer.Ordinal)
    {
        "GoogleCalendarConfig",
        "GoogleDriveConfig",
        "MoodleConfig",
        "RegistryConfig",
        "RegistryLessonFilterConfig",
        "DeadlinesExcelConfig",
        "LessonAttendanceConfig",
        "LessonTopicsConfig",
        "LessonChangesConfig",
        "LabTasksDatabaseConfig",
        "ScheduleDerivationConfig",
    };

    /// <summary>The config behind a block of a settings file, if files may contain it.</summary>
    public NodeDataDescriptor? FindBlock(string name)
    {
        if (!SupportedBlocks.Contains(name))
        {
            return null;
        }

        var key = new NodeDataKey(name);
        return Configs.TryGet(key);
    }
}

/// <summary>Resolves a config known only by its key.</summary>
internal sealed class SettingsValueReader(NodePath path, IServiceProvider services) : INodeDataVisitor<object?>
{
    public object? Visit<T>(NodeDataKey<T> key) where T : class, INodeData<T> => path.ConstructValue(key, services);
}

/// <summary>Sets a deserialized config on a node, and returns that node.</summary>
internal sealed class SettingsValueWriter(MutableNode node, object value) : INodeDataVisitor<MutableNode>
{
    public MutableNode Visit<T>(NodeDataKey<T> key) where T : class, INodeData<T>
    {
        node.GetOrAdd(key)
            .SetValue((T) value);
        return node;
    }
}
