using System.Security.Cryptography;
using System.Text.Json;
using ConvertDocToDocx;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib;
using ScheduleLib.Cli;
using Anton.Utilities.DependencyInjection.ScopePlans;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

public sealed class QueryTests
{
    [Theory]
    [InlineData(new string[0], 0)]
    [InlineData(
        new[]
        {
            "query",
            "lessons",
            "--help",
        },
        0)]
    [InlineData(
        new[]
        {
            "query",
            "lessons",
            "--day",
            "nonsense",
        },
        2)]
    [InlineData(
        new[]
        {
            "query",
            "lessons",
            "--unknown",
        },
        2)]
    public async Task HelpAndParseErrorsDoNotInitialize(string[] args, int expected)
    {
        // The invocation directory contains no schedule data; these must still succeed/fail as parsing requires.
        var exit = await CliHost.Run(args);
        Assert.Equal(expected: expected, actual: exit);
    }

    [Fact]
    public async Task PortableDocxAndXlsxFixtureUsesPredicatesAndCleanJson()
    {
        var all = await Execute(new());
        Assert.NotEmpty(all.GetProperty("data")
            .EnumerateArray());
        var first = all.GetProperty("data")[0];
        var room = first.GetProperty("room")
            .GetString()!;
        string dayText = first.GetProperty("day")
            .GetString()!;
        var day = Enum.Parse<DayOfWeek>(dayText);
        string parityText = first.GetProperty("parity")
            .GetString()!;
        var parity = Enum.Parse<Parity>(parityText);
        var filtered = await Execute(new()
        {
            Room = room,
            Day = day,
            Parity = parity,
            BeforeSlot = first.GetProperty("slot")
                .GetInt32(),
        });
        Assert.NotEmpty(filtered.GetProperty("data")
            .EnumerateArray());
        foreach (var lesson in filtered.GetProperty("data")
                     .EnumerateArray())
        {
            Assert.Equal(
                expected: room,
                actual: lesson.GetProperty("room")
                    .GetString());
            Assert.Equal(
                expected: day.ToString(),
                actual: lesson.GetProperty("day")
                    .GetString());
            var lessonParity = Enum.Parse<Parity>(lesson.GetProperty("parity")
                .GetString()!);
            Assert.True(lessonParity.IsMatch(parity));
            var lessonSlot = lesson.GetProperty("slot")
                .GetInt32();
            var firstSlot = first.GetProperty("slot")
                .GetInt32();
            Assert.True(lessonSlot <= firstSlot);
        }
        Assert.Empty((await Execute(new()
        {
            Day = DayOfWeek.Sunday,
        }))
            .GetProperty("data")
            .EnumerateArray());
    }

    [Fact]
    public async Task MissingInputReturnsConfigurationError()
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        Assert.Equal(
            expected: 3,
            actual: await CliTestHost.Run(
                ["query", "lessons", "--data-dir", temp.Path],
                CliTestHost.FixtureSchedule));
    }

    [Theory]
    [InlineData("lessons")]
    [InlineData("free-hours")]
    public async Task SettingsErrorsAreReportedBeforeSourceErrors(string command)
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var missingProject = Path.Combine(temp.Path, "missing");
        string[] groups = command == "free-hours" ? ["--group", "IA2301"] : [];
        string[] invalidInputs = ["--project", missingProject, "--data-dir", " ", "--json"];
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            var exit = await CliTestHost.Run(["query", command, .. groups, .. invalidInputs]);
            using var result = JsonDocument.Parse(output.ToString());
            Assert.Equal(expected: CliExit.InvalidConfiguration, actual: exit);
            var error = Assert.Single(result.RootElement.GetProperty("errors")
                .EnumerateArray());
            Assert.Equal(
                expected: $"Project directory does not exist: {missingProject}",
                actual: error.GetString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task LegacyWordCapabilityPreservesOriginalOnLinux()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TestTempDirectory("schedulelib-tests");
        var directory = temp.Path;
        Directory.CreateDirectory(directory);
        var input = Path.Combine(directory, "source.doc");
        var output = Path.Combine(directory, "source.docx");
        try
        {
            await File.WriteAllTextAsync(path: input, contents: "original document bytes");
            var hash = SHA256.HashData(await File.ReadAllBytesAsync(input));
            await Assert.ThrowsAsync<PlatformNotSupportedException>(() =>
                DocToDocxConversionHelper.TryConvertFile(
                    inputPath: input,
                    outputPath: output,
                    CancellationToken.None));
            Assert.Equal(expected: hash, actual: SHA256.HashData(await File.ReadAllBytesAsync(input)));
            bool condition = File.Exists(output);
            Assert.False(condition);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task XlsxFixtureProducesLessonsIndependently()
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var directory = temp.Path;
        var zi = Path.Combine(
            directory,
            "2025_sem2",
            "zi");
        Directory.CreateDirectory(zi);
        try
        {
            string sourceFileName3 = Path.Combine(
                AppContext.BaseDirectory,
                "fixtures",
                "2025_sem2",
                "zi",
                "master.xlsx");
            string destFileName2 = Path.Combine(zi, "master.xlsx");
            File.Copy(
                sourceFileName: sourceFileName3,
                destFileName: destFileName2);
            Assert.NotEmpty((await Execute(new(), directory))
                .GetProperty("data")
                .EnumerateArray());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ParserFailureJsonIsOneResultObject()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            Assert.Equal(expected: 2, actual: await CliHost.Run(["query", "lessons", "--json", "--day", "invalid"]));
            using var document = JsonDocument.Parse(output.ToString());
            Assert.Equal(
                expected: 2,
                actual: document.RootElement.GetProperty("exitCode")
                    .GetInt32());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Theory]
    [InlineData("lessons")]
    [InlineData("free-hours")]
    [InlineData("free-rooms")]
    [InlineData("teachers-excel")]
    [InlineData("pdf")]
    [InlineData("ics")]
    [InlineData("website-schedules")]
    [InlineData("website-theses")]
    public async Task SourceRequestsDistinguishTimeoutConnectionFailureAndCallerCancellation(string command)
    {
        var original = Console.Out;

        using var temp = new TestTempDirectory("schedulelib-tests");
        var directory = temp.Path;
        Directory.CreateDirectory(directory);
        try
        {
            foreach (var failure in new[]
                     {
                         "timeout",
                         "connection",
                         "cancel",
                     })
            {
                using var stdout = new StringWriter();
                using var caller = new CancellationTokenSource();
                using var deadline = new CancellationTokenSource();
                // A provider deadline cancels its own linked token, not the caller's token.
                deadline.Cancel();
                Exception exception;
                if (failure == "connection")
                {
                    var httpRequestException = new HttpRequestException("source unavailable");
                    exception = httpRequestException;
                }
                else
                {
                    var operationCanceledException = new OperationCanceledException(deadline.Token);
                    exception = operationCanceledException;
                }

                var error = exception;
                var failure2 = error;
                Action? beforeFailure;
                if (failure == "cancel")
                {
                    beforeFailure = caller.Cancel;
                }
                else
                {
                    beforeFailure = null;
                }

                var initializer = new ScheduleLoadFailure(failure2, beforeFailure);
                var export = new FailingExport(initializer);
                var source = new SourceArguments
                {
                    NoCache = true,
                    DataDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures"),
                };
                var destination = new OutputArguments
                {
                    Directory = Path.Combine(directory, $"{command}{failure}"),
                };
                var result = new ResultArguments
                {
                    Json = true,
                };
                Console.SetOut(stdout);
                var exit = command switch
                {
                    "lessons" => await CliTestHost.Run(
                        ["query", "lessons", "--json", .. CliTestHost.UncachedSource()],
                        services =>
                        {
                            CliTestHost.FixtureSchedule(services);
                            initializer.Register(services);
                        },
                        caller.Token),
                    "free-hours" => await CliTestHost.Run(
                        ["query", "free-hours", "--json", "--group", "IA2301", .. CliTestHost.UncachedSource()],
                        services =>
                        {
                            CliTestHost.FixtureSchedule(services);
                            initializer.Register(services);
                        },
                        caller.Token),
                    "free-rooms" => await export.FreeRooms(
                        source,
                        destination,
                        result,
                        caller.Token),
                    "teachers-excel" => await export.TeachersExcel(
                        source,
                        destination,
                        result,
                        caller.Token),
                    "pdf" => await export.Pdf(
                        source,
                        destination,
                        result,
                        caller.Token),
                    "ics" => await export.Ics(
                        source,
                        destination,
                        result,
                        caller.Token),
                    "website-schedules" => await export.WebsiteSchedules(
                        source,
                        destination,
                        result,
                        caller.Token),
                    "website-theses" => await export.WebsiteTheses(
                        source,
                        destination,
                        result,
                        caller.Token),
                    _ => throw new InvalidOperationException(),
                };
                using var json = JsonDocument.Parse(stdout.ToString());
                int expected2;
                if (failure == "cancel")
                {
                    expected2 = 130;
                }
                else
                {
                    expected2 = 5;
                }

                int actual2 = exit;
                Assert.Equal(expected: expected2, actual: actual2);
                Assert.Equal(
                    expected: exit,
                    actual: json.RootElement.GetProperty("exitCode")
                        .GetInt32());
                Assert.Equal(
                    expected: "failed",
                    actual: json.RootElement.GetProperty("status")
                        .GetString());
                Assert.Empty(json.RootElement.GetProperty("outputs")
                    .EnumerateArray());
                Assert.True(initializer.Called);
                var collection = Directory.EnumerateFiles(
                    path: directory,
                    searchPattern: "*.json",
                    SearchOption.AllDirectories);
                System.Collections.IEnumerable collection2 = collection;
                Assert.Empty(
                    collection2);
            }
        }
        finally
        {
            Console.SetOut(original);
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task NoCacheAssertionDetectsRootPrefixedCacheFiles()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var encoding = System.Text.Encoding.UTF8;
        string s = Path.GetFullPath(fixtures);
        byte[] source = encoding.GetBytes(s);
        byte[] inArray = SHA256.HashData(source);
        var identity = Convert.ToHexStringLower(
            inArray);
        string path1 = fixtures;
        string path2 = $"{identity}_schedule_2025_2.json";
        var cache = Path.Combine(path1, path2);
        await File.WriteAllTextAsync(path: cache, contents: "{}");
        try
        {
            await Assert.ThrowsAsync<Xunit.Sdk.EmptyException>(() => Execute(new()));
        }
        finally
        {
            File.Delete(cache);
        }
        // Restoring the clean source must make the same query pass again.
        await Execute(new());
    }

    private sealed class ScheduleLoadFailure(Exception failure, Action? beforeFailure)
    {
        public bool Called { get; private set; }

        public ValueTask<LoadedSchedule> Fail()
        {
            Called = true;
            beforeFailure?.Invoke();
            return ValueTask.FromException<LoadedSchedule>(failure);
        }

        public void Register(IServiceCollection services)
        {
            services.AddSingleton(this);
            services.RemoveScopeValue<LoadedSchedule>();
            services.AddInitialized<LoadedSchedule, FailingInitializer>();
        }
    }

    private sealed class FailingInitializer(ScheduleLoadFailure failure) : IInitializer<LoadedSchedule>
    {
        public ValueTask<LoadedSchedule> InitializeAsync(CancellationToken cancellationToken) => failure.Fail();
    }

    private sealed class FailingExport(ScheduleLoadFailure failure) : ExportCommands
    {
        protected override void ConfigureServices(IServiceCollection services)
        {
            base.ConfigureServices(services);
            failure.Register(services);
        }
    }

    private static async Task<JsonElement> Execute(QueryArguments query, string? sourceDirectory = null)
    {
        var original = Console.Out;
        var cwd = Environment.CurrentDirectory;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            var exit = await CliTestHost.Run(
                ["query", "lessons", "--json", .. CliTestHost.UncachedSource(sourceDirectory), .. LessonOptions(query)],
                CliTestHost.FixtureSchedule);
            Assert.Equal(expected: 0, actual: exit);
            using var document = JsonDocument.Parse(output.ToString());
            Assert.Equal(
                expected: 1,
                actual: document.RootElement.GetProperty("schemaVersion")
                    .GetInt32());
            Assert.Equal(
                expected: "query lessons",
                actual: document.RootElement.GetProperty("command")
                    .GetString());
            Assert.Equal(expected: cwd, actual: Environment.CurrentDirectory);

            var fixtureFiles = Directory.EnumerateFiles(
                path: Path.Combine(AppContext.BaseDirectory, "fixtures"),
                searchPattern: "*schedule_*.json",
                SearchOption.AllDirectories);
            Assert.Empty(
                fixtureFiles);
            return document.RootElement.Clone();
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private static IEnumerable<string> LessonOptions(QueryArguments query)
    {
        if (query.Room is { } room)
        {
            yield return "--room";
            yield return room;
        }

        if (query.Day is { } day)
        {
            yield return "--day";
            yield return day.ToString();
        }

        if (query.Parity is { } parity)
        {
            yield return "--parity";
            yield return parity.ToString();
        }

        if (query.BeforeSlot is { } slot)
        {
            yield return "--before-slot";
            yield return slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
