using Anton.Utilities.LayeredData;
using ScheduleLib.Parsing;

namespace ScheduleLib.Application.Config;

/// <summary>
/// The teacher marker: which teacher's layer a scope's settings come from. Immutable; a scope that
/// selects another teacher receives another marker.
/// </summary>
[LayeredData]
public sealed partial record class TeacherLayerConfig
{
    public Name? Name { get; init; }

    public Name TeacherName => Name ?? throw new TeacherLayerConfigMissingException();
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
                Name = name,
            };
            layerBuilder.Builder<TeacherLayerConfig>()
                .Enable()
                .SetValue(marker);
            configure?.Invoke(layerBuilder);
            return layerBuilder;
        }
    }
}
