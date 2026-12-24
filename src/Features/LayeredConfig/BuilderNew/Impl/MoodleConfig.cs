using Anton.Utilities.LayeredData;
using ScheduleLib.Scraping.Common.Config;

namespace ScheduleLib.Application.Config;

[LayeredData]
public sealed partial class MoodleConfig : ICredentialsHolder
{
    public CredentialsSource? Credentials { get; set; }
}
