using System.Diagnostics;
using Anton.Utilities;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.Layers;
using Anton.Utilities.Layers.Json;
using Anton.Utilities.ScopedConfigs;
using Anton.Utilities.Trees;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib.Application.Core;
using ScheduleLib.JsonConverters;

namespace ScheduleLib.Application.Config;

public static class MarkerConfigExtension
{
    public readonly record struct MarkerNode(TeacherLayerConfig Config, NodeBuilder Builder);

    public static void AddLayeredConfigs(this IServiceCollection services)
    {
        MarkerDataHelper.Register(services);
        services.AddLayeredConfigLayeredData();
        services.ConfigureNodeDataJsonSerialization(options =>
        {
            options.Converters.Add(new NameJsonConverter());
            options.Converters.Add(new ConfigColorConverter());
            options.TypeInfoResolverChain.Add(GoogleJsonContext.Default);
        });
    }

    private readonly record struct NodeDeletion(MutableNode Parent, MutableNode Node);

    extension(TreeBuilder b)
    {
        public IEnumerable<MarkerNode> GetMarkerNodes()
        {
            // NOTE:
            // We assume that a TeacherLayerConfig exists on ALL levels of the layers.
            // But we only consider the last such layers.
            MarkerNode ProjectValue(DfsEnumerationContext<MutableNode> x)
            {
                if (x.Node.Get<TeacherLayerConfig>() is not { } config)
                {
                    return default;
                }
                var value = config.GetValue();
                if (value == null)
                {
                    throw new TeacherLayerConfigMissingException();
                }
                var nodeBuilder = b.CreateBuilder(x.Node);
                return new(value, nodeBuilder);
            }

            return b.BaseNode
                .Dfs()
                .Process()
                .Where(x => x.Node.IsLeaf())
                .Select(ProjectValue)
                .WhereNotDefault();
        }

        public void RemoveNodes(Func<MutableNode, bool> pred)
        {
            var deletionList = b.BaseNode
                .Dfs(x => x.AddParent())
                .SkipNodes(1)
                .WithState(DfsVisitationState.BeforeProcess)
                .Where(x => pred(x.Node))
                .Select(c =>
                {
                    c.Controller.Action = DfsAction.PreventRecursionOnce;
                    var parent = c.Get(ParentContext<MutableNode>.Key).Parent;
                    Debug.Assert(parent != null);
                    return new NodeDeletion(Parent: parent, Node: c.Node);
                })
                .ToList();
            foreach (var x in deletionList)
            {
                b.CreateBuilder(x.Parent)
                    .RemoveNode(x.Node);
            }
        }

        public IEnumerable<TeacherLayerConfig> GetAllMarkers()
        {
            return b.GetMarkerNodes()
                .Select(x => x.Config);
        }
    }
}

public sealed class MarkerDataHelper : MarkerDataHelperBase<TeacherLayerConfig>
{
    private readonly TreeBuilder _builder;

    public MarkerDataHelper(
        TreeBuilder builder)
    {
        _builder = builder;
    }

    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<IMarkerDataHelper, MarkerDataHelper>();
        // Hosts without settings supply the teacher marker when they open a scope.
        services.AddSeed<TeacherLayerConfig>();
        // DataProvider reads the marker through its marker helper and the scope's provider,
        // so opening a scope for it requires the marker.
        services.AddHiddenNeeds<DataProvider, TeacherLayerConfig>();
    }

    public override TeacherLayerConfig GetMarkerData(IServiceProvider sp)
    {
        var config = sp.GetRequiredService<TeacherLayerConfig>();
        return config;
    }

    public override NodePath<MutableNode>? GetCurrentPath(TeacherLayerConfig config)
    {
        var c = _builder.BaseNode
            .Dfs()
            .AddPath()
            .Process()
            .Where(x => x.Node.IsLeaf())
            .Where(x => CheckEquality(
                existing: x.Node.Get<TeacherLayerConfig>()?.GetValue(),
                scoped: config))
            .FirstOrDefault();
        if (c.Node is null)
        {
            return null;
        }
        var ret = c.Get(NodePathContext<MutableNode>.Key)
            .ToPath();
        return ret;

        static bool CheckEquality(TeacherLayerConfig? existing, TeacherLayerConfig scoped)
        {
            if (existing is null)
            {
                return false;
            }

            if (existing.TeacherName.Equals(scoped.TeacherName))
            {
                return true;
            }

            return false;
        }
    }
}
