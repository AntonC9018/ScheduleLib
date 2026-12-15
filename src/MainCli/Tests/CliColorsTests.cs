using ScheduleLib.Cli;

public sealed class CliColorsTests
{
    [Theory]
    [InlineData(false, null, true)]
    [InlineData(false, "", true)]
    [InlineData(false, "1", false)]
    [InlineData(true, null, false)]
    public void ColorsOnlyTerminalsThatAllowIt(bool isRedirected, string? noColor, bool expected)
    {
        var actual = CliColors.ShouldColor(isRedirected: isRedirected, noColor: noColor);

        Assert.Equal(expected: expected, actual: actual);
    }

    [Fact]
    public void FormatsProblemInRedOnlyWhenColored()
    {
        var colored = CliColors.FormatProblem("problem", useColor: true);
        var plain = CliColors.FormatProblem("problem", useColor: false);

        Assert.Equal(expected: "\e[31mproblem\e[0m", actual: colored);
        Assert.Equal(expected: "problem", actual: plain);
    }
}
