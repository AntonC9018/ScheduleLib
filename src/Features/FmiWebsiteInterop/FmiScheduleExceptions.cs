using System.Collections.Immutable;

namespace FmiWebsiteInterop;

public enum FmiFileFormat
{
    Pdf,
    Workbook,
}

/// <summary>A link of the website leads to something else, such as a sign-in page.</summary>
public sealed class UnexpectedFmiFileException(Uri url, FmiFileFormat format)
    : FormatException($"{url} did not return a {format} file.")
{
    public Uri Url { get; } = url;
    public FmiFileFormat Format { get; } = format;
}

/// <summary>The program asks for a kind of file that it can't recognize.</summary>
public sealed class UnsupportedFmiFileFormatException(FmiFileFormat format)
    : NotSupportedException($"There is no signature for {format} files.")
{
    public FmiFileFormat Format { get; } = format;
}

public sealed class UnexpectedFmiStudyYearException(string numeral)
    : FormatException($"'{numeral}' isn't a study year.")
{
    public string Numeral { get; } = numeral;
}

public sealed class UnexpectedFmiScheduleYearsException(ImmutableArray<int> years)
    : FormatException(
        $"Expected the timetables of the three years of day students, but the years are: {string.Join(", ", years)}.")
{
    public ImmutableArray<int> Years { get; } = years;
}

public sealed class AmbiguousFmiScheduleLinksException(int year)
    : FormatException($"Ambiguous schedule PDF links for year {year}.")
{
    public int Year { get; } = year;
}

public sealed class InvalidFmiScheduleUploadDateException(string value)
    : FormatException($"Invalid schedule upload date: {value}")
{
    public string Value { get; } = value;
}
