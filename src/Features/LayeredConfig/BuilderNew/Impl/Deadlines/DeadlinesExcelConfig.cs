using System.ComponentModel.DataAnnotations;
using System.Drawing;
using Anton.Utilities.Layers;

namespace ScheduleLib.Application.Core;

[LayeredData]
public sealed partial class DeadlinesExcelConfig
{
    public Color? GoodColor { get; set; }
    public Color? BadColor { get; set; }
    [Range(minimum: 0, maximum: int.MaxValue)] public int? LessonDelayLimit { get; set; }
    public int? MaxTaskRows { get; set; }
    public float? ColumnWidth { get; set; }
}
