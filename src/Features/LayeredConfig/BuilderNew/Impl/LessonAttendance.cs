using Anton.Utilities.BasicOperations;
using Anton.Utilities.Building;
using Anton.Utilities.Layers;
using OnlineRegistry.AttendanceExcel;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Application.Config;

public sealed class LessonAttendanceSource
{
    [Key] public string? FilePath { get; set; }
    public int? StudentNameColumn { get; set; }
    public Dictionary<string, string>? WorksheetNames { get; set; }
    public RepeatedCourseBehavior? RepeatedCourseBehavior { get; set; }
    public CellValueFormat? CellValueFormat { get; set; }
    public HeaderFormatType? HeaderFormat { get; set; }
    public AttendanceDateMode? DateMode { get; set; }
}

[LayeredData]
public sealed partial class LessonAttendanceConfig
{
    // Need a way to allow to remove an item by key.
    public List<LessonAttendanceSource> Sources { get; set; } = [];
    [Optional] public Attendance? MissingDaysFiller { get; set; }
}

public partial class Extensions
{
    extension(NodeDataBuilder<LessonAttendanceConfig> builder)
    {
        public void Source(Action<LessonAttendanceSource> configure)
        {
            builder.Source(null, configure);
        }

        public void Source(string? filePath, Action<LessonAttendanceSource> configure)
        {
            var config = builder.Value();
            // for now, use the file path as the id.
            var other = config.Sources.Find(other => other.FilePath == filePath);
            if (other is null)
            {
                other = new();
                other.FilePath = filePath;
                config.Sources.Add(other);
            }
            configure(other);
        }
    }
}
