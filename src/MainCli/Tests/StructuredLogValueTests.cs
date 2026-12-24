using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScheduleLib.Cli;
using ScheduleLib.Parsing;

public sealed class StructuredLogValueTests
{
    [Fact]
    public void NamesAreWrittenAsText()
    {
        var expected = NameHelper.Parse("Popescu Ion");
        var found = NameHelper.Parse("Ionescu Maria");

        var record = LogOne(logger => logger.LogWarning(
            "Expected {Expected}, found {Found} in {FileCount} files",
            expected,
            found,
            3));

        Assert.Equal(
            expected: "Expected Popescu Ion, found Ionescu Maria in 3 files",
            actual: record.GetProperty("message")
                .GetString());
        var properties = record.GetProperty("properties");
        Assert.Equal(
            expected: "Popescu Ion",
            actual: properties.GetProperty("Expected")
                .GetString());
        Assert.Equal(
            expected: "Ionescu Maria",
            actual: properties.GetProperty("Found")
                .GetString());
        Assert.Equal(
            expected: 3,
            actual: properties.GetProperty("FileCount")
                .GetInt32());
    }

    public static TheoryData<string, object, string> ShapesWithoutJsonForm
    {
        get
        {
            return new()
            {
                { "Value {Value}", double.NaN, "NaN" },
                { "Value {Value}", double.PositiveInfinity, "Infinity" },
                { "Value {Value}", float.NegativeInfinity, "-Infinity" },
                { "Value {Value}", (nint) 5, "5" },
                { "Value {Value}", typeof(string), "System.String" },
                { "Value {@Value}", typeof(string), "System.String" },
                { "Value {Value}", new ByRefProperty(7), "by-ref 7" },
            };
        }
    }

    [Theory]
    [MemberData(nameof(ShapesWithoutJsonForm))]
    public void ValuesWithoutJsonFormAreWrittenAsText(
        string template,
        object value,
        string expected)
    {
        var record = LogOne(logger => logger.LogInformation(template, value));

        var expectedMessage = $"Value {expected}";
        Assert.Equal(
            expected: expectedMessage,
            actual: record.GetProperty("message")
                .GetString());
        Assert.Equal(
            expected: expected,
            actual: record.GetProperty("properties")
                .GetProperty("Value")
                .GetString());
    }

    private static JsonElement LogOne(Action<ILogger> log)
    {
        var output = new CliOutput(
            command: "synthetic command",
            runId: "synthetic-run",
            json: false,
            jsonl: true);
        var services = new ServiceCollection();
        CliLogging.Register(services);
        using var provider = services.BuildServiceProvider();
        var logger = provider.GetRequiredService<ILoggerFactory>()
            .CreateLogger("synthetic");
        var originalError = Console.Error;
        using var stderr = new StringWriter();
        try
        {
            Console.SetError(stderr);
            using var routing = CliLogging.Use(output);
            log(logger);
        }
        finally
        {
            Console.SetError(originalError);
        }

        var line = Assert.Single(stderr.ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries));
        using var record = JsonDocument.Parse(line);
        return record.RootElement.Clone();
    }

    // The same shape as Name.Fields, which System.Text.Json cannot serialize.
    private sealed class ByRefProperty(int value)
    {
        private readonly int _value = value;

        public ref readonly int Value => ref _value;

        public override string ToString() => $"by-ref {_value}";
    }
}
