using System.Globalization;
using System.Text.RegularExpressions;
using ScheduleLib.Parsing;

namespace FmiScheduleUpdates;

/// <summary>Reads the labels of days, such as "Luni, 26.10.2026" and "15 decembrie 2026, Marți".</summary>
internal sealed partial class DayLabel(DayNameParser dayNames)
{
    private static readonly string[] MonthNames =
    [
        "ianuarie", "februarie", "martie", "aprilie", "mai", "iunie",
        "iulie", "august", "septembrie", "octombrie", "noiembrie", "decembrie",
    ];

    public static bool IsLabel(string text) => Label.IsMatch(text);

    public DateOnly Parse(string text)
    {
        var match = Label.Match(text);
        if (!match.Success || ReadDate(match) is not { } date)
        {
            throw new UnexpectedDayException(text);
        }
        if (dayNames.Map(match.Groups["name"].Value) != date.DayOfWeek)
        {
            throw new WrongDayOfWeekException(date, match.Groups["name"].Value);
        }
        return date;
    }

    private static DateOnly? ReadDate(Match label)
    {
        int month = label.Groups["month"] is { Success: true } number
            ? ParseNumber(number)
            : Array.IndexOf(MonthNames, label.Groups["monthName"].Value.ToLowerInvariant()) + 1;
        int year = ParseNumber(label.Groups["year"]);
        int day = ParseNumber(label.Groups["day"]);
        if (month is < 1 or > 12)
        {
            return null;
        }
        if (day < 1 || day > DateTime.DaysInMonth(year: year, month: month))
        {
            return null;
        }
        return new(
            year: year,
            month: month,
            day: day);

        static int ParseNumber(Group group) => int.Parse(group.Value, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(
        """
        ^\s*
        (?:
            (?<name>\p{L}+)\s*,\s*(?<day>\d{1,2})\.(?<month>\d{1,2})\.(?<year>20\d{2})
            |
            (?<day>\d{1,2})\s+(?<monthName>\p{L}+)\s+(?<year>20\d{2})\s*,\s*(?<name>\p{L}+)
        )
        \s*$
        """,
        RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Label { get; }
}
