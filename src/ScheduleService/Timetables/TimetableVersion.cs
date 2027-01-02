using System.Security.Cryptography;
using System.Text.Json;

namespace ScheduleService.Timetables;

/// <summary>Identifies what a timetable says, whichever files and imports it came from.</summary>
public static class TimetableVersion
{
    private const int Length = 16;

    public static string Of(Timetable timetable)
    {
        var content = JsonSerializer.SerializeToUtf8Bytes(timetable, ServiceJson.Options);
        var hash = SHA256.HashData(content);
        return Convert.ToHexStringLower(hash)[..Length];
    }
}
