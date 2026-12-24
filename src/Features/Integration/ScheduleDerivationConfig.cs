using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.LayeredData;
using Anton.Utilities.LayeredData.TreeEnumeration;

namespace ScheduleLib.Application.Config;

[LayeredData]
public sealed partial class ScheduleDerivationConfig
{
    [Optional] public bool? AutoMergeLabSubGroups { get; set; }
}

public sealed class CodeScheduleDerivationFactory(TreeBuilder tree) : IFactory<ScheduleDerivationOptions>
{
    public ScheduleDerivationOptions Create()
    {
        var defaults = new NodePath([tree.BaseNode]);
        var config = defaults.ConstructValue(ScheduleDerivationConfig.Key, tree.SingletonServiceProvider);
        return new()
        {
            AutoMergeLabSubGroups = config?.AutoMergeLabSubGroups ?? false,
        };
    }
}

public sealed class ScheduleDerivationOptions
{
    public bool AutoMergeLabSubGroups { get; init; }
}
