using Anton.Utilities.Building;
using Anton.Utilities.Layers;

namespace ScheduleLib.Application.Config;

[LayeredData]
public sealed partial class GoogleCalendarConfig
{
    public GoogleCredentialsConfig? Credentials { get; set; }
    [Default("Lessons")] public string? CalendarName { get; set; }

    [Validate]
    internal static void Validate(BuiltGoogleCalendarConfig config)
    {
        if (config.CalendarName == "primary")
        {
            throw new PrimaryGoogleCalendarNotAllowedException();
        }
    }
}
