using Anton.Utilities.LayeredData;

namespace ScheduleLib.Application.Config;

[LayeredData]
public sealed partial class GoogleDriveConfig
{
    public string? DriveFolderName { get; set; }
    public GoogleCredentialsConfig? Credentials { get; set; }
}
