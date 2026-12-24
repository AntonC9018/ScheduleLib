using System.Drawing;
using Anton.Utilities.LayeredData;

namespace ScheduleLib.Application.Core;

[LayeredData]
public sealed partial class DeadlinesExcelConfig
{
    public Color? GoodColor { get; set; }
    public Color? BadColor { get; set; }
    public int? LessonDelayLimit { get; set; }
    public int? MaxTaskRows { get; set; }
    public float? ColumnWidth { get; set; }
}
