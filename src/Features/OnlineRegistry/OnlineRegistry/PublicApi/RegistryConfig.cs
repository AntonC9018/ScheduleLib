using Anton.Utilities.Building;
using Anton.Utilities.Layers;
using Anton.Utilities.Layers.Json;
using Anton.Utilities.ScopedConfigs;
using Microsoft.Extensions.DependencyInjection;
using OnlineRegistry.AttendanceExcel;
using ScheduleLib.Scraping.Common.Config;

namespace ScheduleLib.OnlineRegistry;

[LayeredData]
public sealed partial class RegistryConfig : ICredentialsHolder
{
    /// <summary>Minimum spacing between registry HTTP requests. Zero disables throttling for experiments.</summary>
    public static readonly TimeSpan DefaultHttpCallDelay = TimeSpan.FromSeconds(0.5);

    public CredentialsSource? Credentials { get; set; }

    [Default(OnlineRegistry.ExtraLessonInstanceAction.LeaveAlone)]
    public ExtraLessonInstanceAction? ExtraLessonInstanceAction { get; set; }

    public IEquationCommandsDerivation? EquationCommandsDerivation { get; set; }

    [DefaultMethod(nameof(DefaultCommandProcessing))]
    public CommandProcessingConfig? CommandProcessingConfig { get; set; }

    public List<RegistryGroupMatchRule> GroupMatchRules { get; set; } = [];
    public List<RegistryLabMergeRule> LabMerges { get; set; } = [];
    public List<RegistryAssessmentRule> Assessments { get; set; } = [];
    [DefaultMethod(nameof(DefaultDelay))] public TimeSpan? HttpCallDelay { get; set; }
    [DefaultMethod(nameof(NoNames))] public Dictionary<string, string>? CourseNames { get; set; }
    [DefaultMethod(nameof(NoNames))] public Dictionary<string, string>? StudentNames { get; set; }
    [Default(2)] public int? CourseNameMaxDistance { get; set; }
    [Optional] public AttendanceMode? SkipAttendance { get; set; }

    internal static CommandProcessingConfig DefaultCommandProcessing() => OnlineRegistry.CommandProcessingConfig.DryRun;
    internal static TimeSpan DefaultDelay() => DefaultHttpCallDelay;
    internal static Dictionary<string, string> NoNames() => [];

    [Validate]
    internal static void Validate(BuiltRegistryConfig config)
    {
        if (config.HttpCallDelay < TimeSpan.Zero)
        {
            throw new InvalidRegistryHttpCallDelayException(config.HttpCallDelay);
        }

        if (config.CourseNameMaxDistance < 0)
        {
            throw new InvalidCourseNameMaxDistanceException(config.CourseNameMaxDistance);
        }
    }
}

public static class ConfigExtensions
{
    extension(IServiceCollection services)
    {
        public void AddOnlineRegistry()
        {
            services.AddOnlineRegistryLayeredData();
            services.ConfigureNodeDataJsonSerialization(CommandProcessingConfigJsonConverter.Register);

            // TODO: This should function as a provider then? doing work in DI is not good.
            services.AddScoped<IRegistryErrorHandler>(sp =>
            {
                var config = sp.GetRequiredService<DataProvider<BuiltRegistryConfig>>()
                    .Get();
                if (config is null)
                {
                    throw new OnlineRegistryNotEnabledException();
                }
                var ret = ActivatorUtilities.CreateInstance<RegistryErrorLogger>(sp);
                ret.ExtraLessonAction = config.ExtraLessonInstanceAction;
                return ret;
            });

            services.AddScoped<RegistrySyncDiagnostics>();
            AttendanceListsExcelParser.Register(services);
        }
    }

    extension(NodeBuilder builder)
    {
        public NodeDataBuilder<RegistryConfig> Registry() => builder.Builder<RegistryConfig>();
    }

    extension(NodeDataBuilder<RegistryConfig> builder)
    {
        public void ExtraLessonAction(ExtraLessonInstanceAction action)
        {
            builder.Value().ExtraLessonInstanceAction = action;
        }

        public void CommandDerivation<T>() where T : IEquationCommandsDerivation, new()
        {
            builder.Value().EquationCommandsDerivation = new T();
        }

        public void ProcessingFlags(CommandProcessingConfig flags)
        {
            builder.Value().CommandProcessingConfig = flags;
        }

        public void HttpCallDelay(TimeSpan delay)
        {
            builder.Value().HttpCallDelay = delay;
        }
    }
}
