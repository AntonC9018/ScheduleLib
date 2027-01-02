using System.Globalization;

namespace FmiScheduleUpdates;

/// <summary>Reads times such as "8:00" and "17.30".</summary>
internal static class EntryTime
{
    public static TimeOnly Parse(string text)
    {
        if (!TimeOnly.TryParseExact(
                s: text.Replace(oldChar: '.', newChar: ':'),
                format: "H:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var time))
        {
            throw new UnexpectedEntryTimeException(text);
        }
        return time;
    }
}
