using Anton.Utilities.Layers;
using ScheduleLib.Parsing;

namespace ScheduleLib.Application.Config;

/// <summary>
/// The teacher marker: which teacher's layer a scope's settings come from. Immutable; a scope that
/// selects another teacher receives another marker.
/// </summary>
[LayeredData]
public sealed partial record class TeacherLayerConfig
{
    /// <summary>Null in a scope that has no selected teacher.</summary>
    public Name? TeacherName { get; init; }

    public Name RequireTeacherName()
    {
        if (TeacherName is { } ret)
        {
            return ret;
        }

        throw new TeacherLayerConfigMissingException();
    }
}

public partial class Extensions
{
    extension(NodeBuilder builder)
    {
        public NodeBuilder TeacherLayer(
            string nameStr,
            Action<NodeBuilder>? configure = null)
        {
            var name = NameHelper.Parse(nameStr);
            var layerBuilder = builder.AddLayer(LayerKeys.TeacherLayerKey);
            var marker = new TeacherLayerConfig
            {
                TeacherName = name,
            };
            layerBuilder.Builder<TeacherLayerConfig>()
                .Enable()
                .SetValue(marker);
            configure?.Invoke(layerBuilder);
            return layerBuilder;
        }
    }
}
