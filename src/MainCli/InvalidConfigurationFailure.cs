using System.Collections.Immutable;
using System.Text.Json;
using Anton.Utilities.Building;
using ScheduleLib.Application.Core;
using ScheduleLib.Builders;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Cli;

/// <summary>The exceptions that mean that a setting or a source file has to be corrected.</summary>
internal static class InvalidConfigurationFailure
{
    private static readonly ImmutableArray<Type> ExceptionTypes =
    [
        typeof(JsonException),
        typeof(DirectoryNotFoundException),
        typeof(FileNotFoundException),
        typeof(InvalidScheduleSourceException),
        typeof(ScheduleBuildException),
        typeof(LessonChangeConfigurationException),
        typeof(RequiredValueMissingException),
        typeof(InvalidValuesException),
    ];

    public static bool Includes(Type exceptionType) => ExceptionTypes.Any(x => x.IsAssignableFrom(exceptionType));
}
