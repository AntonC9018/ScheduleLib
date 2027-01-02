using System.Globalization;
using ScheduleService.Calendars;

namespace ScheduleService.Api;

internal static class RequestParameters
{
    public static DayOfWeek? ParseDay(string? day)
    {
        if (string.IsNullOrEmpty(day))
        {
            return null;
        }
        if (TryParseDay(day) is not { } parsed)
        {
            throw new InvalidParameterException(parameter: "day", problem: "has to be a day such as tuesday");
        }
        return parsed;
    }

    public static Parity? ParseParity(string? parity)
    {
        return parity?.ToLowerInvariant() switch
        {
            null or "" => null,
            "odd" => Parity.OddWeek,
            "even" => Parity.EvenWeek,
            _ => throw new InvalidParameterException(parameter: "parity", problem: "has to be odd or even"),
        };
    }

    /// <param name="day">A date, or a day of the week that stands for the next such day.</param>
    /// <param name="clock">Tells which day is next.</param>
    public static DateOnly ParseDate(string day, FacultyClock clock)
    {
        if (TryParseDay(day) is { } dayOfWeek)
        {
            return clock.Next(dayOfWeek);
        }
        if (DateOnly.TryParseExact(
                s: day,
                format: "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            return date;
        }
        throw new InvalidParameterException(
            parameter: "day",
            problem: "has to be a day such as tuesday, or a date such as 2026-09-15");
    }

    private static DayOfWeek? TryParseDay(string text)
    {
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            if (text.Equals(day.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return day;
            }
        }
        return null;
    }
}
