namespace ScheduleLib.Cli;

public static class CliColors
{
    private const string Red = "\e[31m";
    private const string Reset = "\e[0m";

    /// <summary>See https://no-color.org.</summary>
    public static bool ShouldColor(bool isRedirected, string? noColor)
    {
        if (isRedirected)
        {
            return false;
        }
        if (string.IsNullOrEmpty(noColor))
        {
            return true;
        }

        return false;
    }

    public static string FormatProblem(string message, bool useColor)
    {
        if (useColor)
        {
            return $"{Red}{message}{Reset}";
        }
        return message;
    }
}
