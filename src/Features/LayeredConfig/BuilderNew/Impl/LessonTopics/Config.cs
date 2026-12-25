using Anton.Utilities.BasicOperations;
using Anton.Utilities.Layers;
using ScheduleLib.Application.Core.Topics;

namespace ScheduleLib.Application.Config;

[LayeredData]
public sealed partial class LessonTopicsConfig
{
    public List<LessonTopicSourceDefinition> Sources { get; set; } = [];
    public List<LessonNameProviderConfig> FallbackProviders { get; set; } = [];
}

public sealed class LessonNameProviderConfig
{
    [Key] public required LessonType LessonType { get; set; }
    public required ILessonNameProviderFactory Provider { get; set; }
}

public interface ILessonTopicSource
{
    public ValueTask Configure(
        AllLessonTopicsDatabaseBuilder builder,
        CancellationToken cancellationToken);
}

[OpenHierarchy]
public interface LessonTopicSourceDefinition
{
    ILessonTopicSource Create(IServiceProvider sp);
}
