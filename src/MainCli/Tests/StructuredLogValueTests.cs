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

    [Fact]
    public void NestedValuesWithoutJsonFormAreWrittenAsText()
    {
        double[] values = [1.5, double.NaN];

        var record = LogOne(logger => logger.LogInformation("Values {Values}", values));

        var written = record.GetProperty("properties")
            .GetProperty("Values");
        Assert.Equal(
            expected: 1.5,
            actual: written[0]
                .GetDouble());
        Assert.Equal(
            expected: "NaN",
            actual: written[1]
                .GetString());
    }

    public static TheoryData<object, string, string> TimeKeysWithinOneSecondOrMinute
    {
        get
        {
            var time = TimeOnly.MinValue;
            var dateTime = DateTime.UnixEpoch;
            var offsetTime = DateTimeOffset.UnixEpoch;
            return new()
            {
                {
                    new Dictionary<TimeOnly, int>
                    {
                        [time] = 1,
                        [time.Add(TimeSpan.FromSeconds(30))] = 2,
                    },
                    "00:00:00.0000000", "00:00:30.0000000"
                },
                {
                    new Dictionary<DateTime, int>
                    {
                        [dateTime] = 1,
                        [dateTime.AddMilliseconds(5)] = 2,
                    },
                    "1970-01-01T00:00:00.0000000Z", "1970-01-01T00:00:00.0050000Z"
                },
                {
                    new Dictionary<DateTimeOffset, int>
                    {
                        [offsetTime] = 1,
                        [offsetTime.AddMilliseconds(5)] = 2,
                    },
                    "1970-01-01T00:00:00.0000000+00:00", "1970-01-01T00:00:00.0050000+00:00"
                },
            };
        }
    }

    [Theory]
    [MemberData(nameof(TimeKeysWithinOneSecondOrMinute))]
    public void DictionaryKeysKeepTheirPrecision(
        object dictionary,
        string firstKey,
        string secondKey)
    {
        var record = LogOne(logger => logger.LogInformation("Counts {Counts}", dictionary));

        var counts = record.GetProperty("properties")
            .GetProperty("Counts");
        Assert.Equal(
            expected: 1,
            actual: counts.GetProperty(firstKey)
                .GetInt32());
        Assert.Equal(
            expected: 2,
            actual: counts.GetProperty(secondKey)
                .GetInt32());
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
