using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib;
using ScheduleLib.Application.Core;
using ScheduleLib.Builders;
using ScheduleLib.Cli;

public sealed class FreeHoursTests
{
    [Theory]
    [InlineData(
        new[]
        {
            "query",
            "free-hours",
            "--help",
        },
        0)]
    [InlineData(
        new[]
        {
            "query",
            "free-hours",
        },
        2)]
    [InlineData(
        new[]
        {
            "query",
            "free-hours",
            "--group",
        },
        2)]
    [InlineData(
        new[]
        {
            "query",
            "free-hours",
            "--group",
            "IA2301",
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
    public async Task SuppliedGroupsReportBothParitiesAndBothOccupancyModes()
    {
        var data = (await Execute(For("M2301", "IA2301")))
            .GetProperty("data");
        Assert.Equal(
            expected: new[]
            {
                "M2301",
                "IA2301",
            },
            actual: data.GetProperty("groups")
                .EnumerateArray()
                .Select(x => x.GetString())
                .ToArray());
        var sections = data.GetProperty("sections")
            .EnumerateArray()
            .ToArray();
        Assert.Equal(expected: 8, actual: sections.Length);
        Assert.Equal(
            expected: new[]
            {
                "M2301/EvenWeek/whole",
                "M2301/EvenWeek/every",
                "IA2301/EvenWeek/whole",
                "IA2301/EvenWeek/every",
                "M2301/OddWeek/whole",
                "M2301/OddWeek/every",
                "IA2301/OddWeek/whole",
                "IA2301/OddWeek/every",
            },
            actual: sections.Select(Name)
                .ToArray());
        foreach (var section in sections)
        {
            Assert.Equal(
                expected: new[]
                {
                    "Monday",
                    "Tuesday",
                    "Wednesday",
                    "Thursday",
                    "Friday",
                },
                actual: section.GetProperty("days")
                    .EnumerateArray()
                    .Select(x => x.GetProperty("day")
                        .GetString())
                    .ToArray());
        }

        // The fixture's two parities differ for M2301 on Wednesday.
        Assert.Equal(expected: "Wednesday: 08:00-11:15,15:00-20:00 | ", actual: Day(sections[0], "Wednesday"));
        string expected2 = "Wednesday: 08:00-11:15,16:45-20:00 | ";
        string actual2 = Day(sections[4], "Wednesday");
        Assert.Equal(expected: expected2, actual: actual2);
        // Every IA2301 lesson is held every week, so its parities are identical.
        Assert.Equal(
            expected:
            "Monday: 08:00-13:00 | Tuesday: 08:00-14:45,18:30-20:00 | Wednesday: 08:00-09:30,13:15-20:00 | Thursday: 08:00-20:00 | Friday: 08:00-11:15,15:00-20:00 | ",
            actual: Days(sections[2]));
        string expected3 = Days(sections[2]);
        string actual3 = Days(sections[6]);
        Assert.Equal(expected: expected3, actual: actual3);
    }

    [Fact]
    public async Task OccupancyModesReportTheActualSubgroupDifference()
    {
        // MIASD2501 has three Tuesday lessons: a whole-group one at 16:45-18:15, one for
        // subgroup I at 15:00-16:30 and one for subgroup II at 18:30-20:00. Only the first
        // one occupies its slot when only whole-group lessons count, so the two modes must
        // report different free intervals for the very same lessons.
        FreeHoursArguments CreateGroupQuery()
        {
            var groups = For("MIASD2501");
            return groups;
        }

        var mia = (await Execute(CreateGroupQuery()))
            .GetProperty("data")
            .GetProperty("sections")
            .EnumerateArray()
            .ToArray();
        Assert.Equal(
            expected: new[]
            {
                "MIASD2501/EvenWeek/whole",
                "MIASD2501/EvenWeek/every",
                "MIASD2501/OddWeek/whole",
                "MIASD2501/OddWeek/every",
            },
            actual: mia.Select(Name)
                .ToArray());
        string expected2 = "Tuesday: 08:00-16:30,18:30-20:00 | ";
        string actual2 = Day(mia[0], "Tuesday");
        Assert.Equal(expected: expected2, actual: actual2);
        string expected3 = "Tuesday: 08:00-14:45 | ";
        string actual3 = Day(mia[1], "Tuesday");
        Assert.Equal(expected: expected3, actual: actual3);
        string expected4 = "Tuesday: 08:00-16:30,18:30-20:00 | ";
        string actual4 = Day(mia[2], "Tuesday");
        Assert.Equal(expected: expected4, actual: actual4);
        string expected5 = "Tuesday: 08:00-14:45 | ";
        string actual5 = Day(mia[3], "Tuesday");
        Assert.Equal(expected: expected5, actual: actual5);

        // DJ2301 is the same story with subgroup I lessons at 16:45-18:15 and 18:30-20:00.
        FreeHoursArguments CreateLawQuery()
        {
            var groups2 = For("DJ2301");
            return groups2;
        }

        var dj = (await Execute(CreateLawQuery()))
            .GetProperty("data")
            .GetProperty("sections")
            .EnumerateArray()
            .ToArray();
        Assert.Equal(
            expected: new[]
            {
                "DJ2301/EvenWeek/whole",
                "DJ2301/EvenWeek/every",
                "DJ2301/OddWeek/whole",
                "DJ2301/OddWeek/every",
            },
            actual: dj.Select(Name)
                .ToArray());
        string expected6 = "Tuesday: 08:00-11:15,13:15-20:00 | ";
        string actual6 = Day(dj[2], "Tuesday");
        Assert.Equal(expected: expected6, actual: actual6);
        string expected7 = "Tuesday: 08:00-11:15,13:15-16:30 | ";
        string actual7 = Day(dj[3], "Tuesday");
        Assert.Equal(expected: expected7, actual: actual7);
    }

    [Theory]
    [InlineData("Mobile", "Audio", true)]
    [InlineData("Mobile", "Shared", false)]
    public void OptionalSubjectOccupiesOnlyWhenEveryoneTakesIt(
        string first,
        string second,
        bool isFree)
    {
        var config = new ImplicitSplitConfigBuilder();
        config.Scope(scope => scope.ChoiceBloc("Bloc", DeclareOptions));
        var builder = new ScheduleBuilder
        {
            ImplicitSplitConfig = config.Build(),
        };
        builder.EnableLookupModule();
        foreach (var course in new[] { first, second })
        {
            var lesson = builder.RegularLesson();
            lesson.Course(builder.Course(course));
            lesson.Group(builder.Group("IA2401"));
            lesson.DayOfWeek(DayOfWeek.Monday);
            lesson.TimeSlot(TimeSlot.First);
        }
        var handler = new PrintFreeHoursOfGroupTaskHandler(
            builder.Build(),
            new(),
            LessonTimeConfig.CreateDefault());

        var section = handler.Sections(["IA2401"])
            .First(x => x.Mode == FreeHoursOccupancyMode.WholeGroupAndUnspecializedOptionalLessonsOccupy);

        var monday = section.Days.Single(day => day.Day == DayOfWeek.Monday);
        Assert.Equal(expected: isFree, actual: monday.Intervals[0].Start == TimeSlot.First);
        return;

        static void DeclareOptions(ChoiceBlocDeclarationBuilder bloc)
        {
            bloc.Option("Mobile", "Mobile");
            bloc.Option("Audio", "Audio");
        }
    }

    [Fact]
    public async Task TextOutputIsStructured()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            var args = Arguments(["IA2301"], json: false);
            Assert.Equal(
                expected: 0,
                actual: await CliTestHost.Run(args, CliTestHost.FixtureSchedule));

            Assert.Equal(
                expected: new[]
                {
                    "IA2301, EvenWeek week, whole-group lessons and unspecialized optional lessons occupy their slot",
                    "  Monday: 08:00-13:00",
                    "  Tuesday: 08:00-14:45, 18:30-20:00",
                    "  Wednesday: 08:00-09:30, 13:15-20:00",
                    "  Thursday: 08:00-20:00",
                    "  Friday: 08:00-11:15, 15:00-20:00",
                    "IA2301, EvenWeek week, every lesson occupies its slot",
                    "  Monday: 08:00-13:00",
                    "  Tuesday: 08:00-14:45, 18:30-20:00",
                    "  Wednesday: 08:00-09:30, 13:15-20:00",
                    "  Thursday: 08:00-20:00",
                    "  Friday: 08:00-11:15, 15:00-20:00",
                    "IA2301, OddWeek week, whole-group lessons and unspecialized optional lessons occupy their slot",
                    "  Monday: 08:00-13:00",
                    "  Tuesday: 08:00-14:45, 18:30-20:00",
                    "  Wednesday: 08:00-09:30, 13:15-20:00",
                    "  Thursday: 08:00-20:00",
                    "  Friday: 08:00-11:15, 15:00-20:00",
                    "IA2301, OddWeek week, every lesson occupies its slot",
                    "  Monday: 08:00-13:00",
                    "  Tuesday: 08:00-14:45, 18:30-20:00",
                    "  Wednesday: 08:00-09:30, 13:15-20:00",
                    "  Thursday: 08:00-20:00",
                    "  Friday: 08:00-11:15, 15:00-20:00",
                },
                actual: output.ToString()
                    .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task ExistingTaskTextRenderingIsUnchanged()
    {
        await using var provider = CliTestHost.CreateServices(CliTestHost.FixtureSchedule);
        await using var scope = await provider.OpenScope<PrintFreeHoursOfGroupTaskHandler>(Source());
        var builder = new StringBuilder();
        scope.Handler.Run(new()
        {
            Groups = ["IA2301", "M2301"],
            StringBuilder = builder,
        });
        string[] everyWeek =
        [
            "Luni:8:00-13:00", "Marţi:8:00-14:45,18:30-20:00", "Miercuri:8:00-9:30,13:15-20:00", "Joi:8:00-20:00",
            "Vineri:8:00-11:15,15:00-20:00",
        ];
        string[] m2301Par =
        [
            "Luni:8:00-13:00,16:45-20:00", "Marţi:8:00-11:15,16:45-20:00", "Miercuri:8:00-11:15,15:00-20:00",
            "Joi:8:00-9:30,13:15-20:00", "Vineri:8:00-9:30,16:45-20:00",
        ];
        string[] m2301Impar =
        [
            "Luni:8:00-13:00,16:45-20:00", "Marţi:8:00-11:15,16:45-20:00", "Miercuri:8:00-11:15,16:45-20:00",
            "Joi:8:00-9:30,15:00-20:00", "Vineri:8:00-9:30,16:45-20:00",
        ];

        var parIa2301Optional = Block(
            parity: "par",
            @group: "IA2301",
            true,
            everyWeek);
        var parIa2301 = Block(
            parity: "par",
            @group: "IA2301",
            false,
            everyWeek);
        var parM2301Optional = Block(
            parity: "par",
            @group: "M2301",
            true,
            m2301Par);
        var parM2301 = Block(
            parity: "par",
            @group: "M2301",
            false,
            m2301Par);
        var imparIa2301Optional = Block(
            parity: "impar",
            @group: "IA2301",
            true,
            everyWeek);
        var imparIa2301 = Block(
            parity: "impar",
            @group: "IA2301",
            false,
            everyWeek);
        var imparM2301Optional = Block(
            parity: "impar",
            @group: "M2301",
            true,
            m2301Impar);
        var imparM2301 = Block(
            parity: "impar",
            @group: "M2301",
            false,
            m2301Impar);
        var expected = string.Concat(
            parIa2301Optional,
            parIa2301,
            parM2301Optional,
            parM2301,
            imparIa2301Optional,
            imparIa2301,
            imparM2301Optional,
            imparM2301);

        Assert.Equal(
            expected: expected,
            actual: builder.ToString()
                .Replace("\r\n", "\n"));

        static string Block(
            string parity,
            string group,
            bool isOptional,
            string[] days) =>
            $"paritatea: {parity}, grupa: {group}, optional?: {isOptional}\n{string.Join("\n", days)}\n\n";
    }

    [Fact]
    public async Task UnknownGroupFailsClearlyWithoutWarnings()
    {
        var result = await Execute(For("IA2301", "NOPE"), expected: 2);
        Assert.Equal(
            expected: "failed",
            actual: result.GetProperty("status")
                .GetString());
        var dataKind = result.GetProperty("data").ValueKind;
        Assert.Equal(expected: JsonValueKind.Null, actual: dataKind);
        Assert.Equal(
            expected: 2,
            actual: result.GetProperty("exitCode")
                .GetInt32());
        Assert.Equal(
            expected: new[]
            {
                "Unknown group 'NOPE'.",
            },
            actual: result.GetProperty("errors")
                .EnumerateArray()
                .Select(x => x.GetString())
                .ToArray());
        Assert.Empty(result.GetProperty("warnings")
            .EnumerateArray()
            .Select(x => x.GetString()));

        var suggestion = await Execute(For("ia2301"), expected: 2);
        Assert.Equal(
            expected: "Unknown group 'ia2301'. Did you mean 'IA2301'?",
            actual: suggestion.GetProperty("errors")[0]
                .GetString());
    }

    [Fact]
    public async Task RepeatedGroupIsReportedOnceWithAWarning()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            var args = Arguments(["IA2301", "IA2301"]);
            Assert.Equal(
                expected: 0,
                actual: await CliTestHost.Run(args, CliTestHost.FixtureSchedule));
            using var result = JsonDocument.Parse(output.ToString());
            Assert.Equal(
                expected: new[]
                {
                    "IA2301",
                },
                actual: result.RootElement.GetProperty("data")
                    .GetProperty("groups")
                    .EnumerateArray()
                    .Select(x => x.GetString())
                    .ToArray());
            Assert.Equal(
                expected: 4,
                actual: result.RootElement.GetProperty("data")
                    .GetProperty("sections")
                    .GetArrayLength());
            Assert.Contains(
                "Repeated group names were reported once.",
                result.RootElement.GetProperty("warnings")
                    .EnumerateArray()
                    .Select(x => x.GetString() ?? ""));
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task ScheduleWithoutLessonsSucceedsWithAFullyFreeWeek()
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var zi = Path.Combine(
            temp.Path,
            "2025_sem2",
            "zi");
        Directory.CreateDirectory(zi);

        var fixtureWorkbookPath = Path.Combine(
            CliTestHost.FixturesDirectory,
            "2025_sem2",
            "zi",
            "master.xlsx");
        using (var workbook = new XLWorkbook(fixtureWorkbookPath))
        {
            workbook.Worksheet(1)
                .Rows(firstRow: 4, lastRow: 18)
                .Delete();
            var xLWorkbook = workbook;
            string file2 = Path.Combine(zi, "master.xlsx");
            xLWorkbook.SaveAs(file2);
        }
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            var args = Arguments(["MIA2501"], dataDirectory: temp.Path);
            Assert.Equal(
                expected: 0,
                actual: await CliTestHost.Run(args, CliTestHost.FixtureSchedule));
            using var result = JsonDocument.Parse(output.ToString());
            var sections = result.RootElement.GetProperty("data")
                .GetProperty("sections")
                .EnumerateArray()
                .ToArray();
            Assert.Equal(expected: 4, actual: sections.Length);
            foreach (var section in sections)
            {
                Assert.Equal(
                    expected:
                    "Monday: 08:00-20:00 | Tuesday: 08:00-20:00 | Wednesday: 08:00-20:00 | Thursday: 08:00-20:00 | Friday: 08:00-20:00 | ",
                    actual: Days(section));
            }
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task CancellationDuringTheCalculationStopsTheHandler()
    {
        await using var provider = CliTestHost.CreateServices(CliTestHost.FixtureSchedule);
        await using var scope = await provider.OpenScope<PrintFreeHoursOfGroupTaskHandler>(Source());
        var handler = scope.Handler;

        var schedule = scope.Services.GetRequiredService<Schedule>();
        var groupId = schedule.EnumerateGroups()
            .Single(x => x.Item.Name == "IA2301").Id;
        var lessons = schedule.EnumerateWeeklyLessons()
            .Where(x => x.Lesson.Groups.Contains(groupId) && x.Date.Parity.IsMatch(Parity.EvenWeek))
            .ToArray();
        Assert.True(lessons.Length > 1);
        using var cancellation = new CancellationTokenSource();
        var enumerated = 0;

        IEnumerable<WeeklyLessonAccessor> CancellingLessons()
        {
            foreach (var lesson in lessons)
            {
                enumerated++;
                cancellation.Cancel();
                yield return lesson;
            }
        }

        Assert.False(cancellation.IsCancellationRequested);
        Assert.Throws<OperationCanceledException>(() =>
            handler.Sections(
                ["IA2301"],
                CancellingLessons(),
                cancellation.Token));
        // Entry checks saw an active token; enumeration triggered cancellation. A final
        // guard alone would consume every lesson instead of stopping at the first one.
        Assert.Equal(expected: 1, actual: enumerated);
        int expected2 = 4;
        var sections = handler.Sections(["IA2301"], CancellationToken.None);
        int actual2 = sections.Length;
        Assert.Equal(expected: expected2, actual: actual2);
    }

    [Fact]
    public async Task CancellationOnceTheScopeOpensIsNotSuccess()
    {
        using var cancellation = new CancellationTokenSource();

        // The scope builds the handler before the calculation starts; cancelling then must
        // turn the run into a cancellation, with no partial result.
        void CancelOnceTheHandlerIsBuilt(IServiceCollection services)
        {
            CliTestHost.FixtureSchedule(services);
            services.AddScoped(sp =>
            {
                var handler = ActivatorUtilities.CreateInstance<PrintFreeHoursOfGroupTaskHandler>(sp);
                cancellation.Cancel();
                return handler;
            });
        }

        var result = await Execute(
            For("IA2301"),
            CancelOnceTheHandlerIsBuilt,
            cancellation.Token,
            expected: 130);
        Assert.Equal(
            expected: 130,
            actual: result.GetProperty("exitCode")
                .GetInt32());
        Assert.Equal(
            expected: "failed",
            actual: result.GetProperty("status")
                .GetString());
        var cancelledDataKind = result.GetProperty("data").ValueKind;
        Assert.Equal(expected: JsonValueKind.Null, actual: cancelledDataKind);
        // The groups were validated before the calculation was cancelled.
        Assert.Equal(
            expected: new[]
            {
                "Free hours inspect every weekly period, not only the latest one.",
            },
            actual: result.GetProperty("warnings")
                .EnumerateArray()
                .Select(x => x.GetString())
                .ToArray());
        Assert.Equal(
            expected: new[]
            {
                "Cancelled.",
            },
            actual: result.GetProperty("errors")
                .EnumerateArray()
                .Select(x => x.GetString())
                .ToArray());
    }

    [Fact]
    public async Task MissingSourceIsAConfigurationError()
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            var args = Arguments(["IA2301"], dataDirectory: temp.Path);
            var exit = await CliTestHost.Run(args, CliTestHost.FixtureSchedule);
            using var result = JsonDocument.Parse(output.ToString());
            Assert.Equal(expected: 3, actual: exit);
            Assert.Equal(
                expected: 3,
                actual: result.RootElement.GetProperty("exitCode")
                    .GetInt32());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private static string Day(JsonElement day)
    {
        var dayNameElement = day.GetProperty("day");
        var dayName = dayNameElement.GetString();
        var intervalsElement = day.GetProperty("intervals");
        var intervalValues = intervalsElement.EnumerateArray();
        var formattedIntervals = string.Join(
            ",",
            intervalValues.Select(FormatInterval));
        return $"{dayName}: {formattedIntervals} | ";

        static string FormatInterval(JsonElement interval)
        {
            var startElement = interval.GetProperty("start");
            var start = startElement.GetString();
            var endElement = interval.GetProperty("end");
            var end = endElement.GetString();
            return $"{start}-{end}";
        }
    }

    private static string Day(JsonElement section, string day)
    {
        return Days(
            section.GetProperty("days")
                .EnumerateArray()
                .Where(x => x.GetProperty("day")
                        .GetString()
                    == day));
    }

    private static string Days(JsonElement section)
    {
        return Days(section.GetProperty("days")
            .EnumerateArray());
    }

    private static string Days(IEnumerable<JsonElement> days) => string.Concat(days.Select(Day));

    private static SourceArguments Source()
    {
        return new()
        {
            NoCache = true,
            DataDirectory = CliTestHost.FixturesDirectory,
        };
    }

    private static FreeHoursArguments For(params string[] groups)
    {
        return new()
        {
            Groups = groups,
        };
    }

    private static Task<JsonElement> Execute(FreeHoursArguments groups, int expected = 0)
    {
        return Execute(
            groups,
            CliTestHost.FixtureSchedule,
            CancellationToken.None,
            expected);
    }

    private static async Task<JsonElement> Execute(
        FreeHoursArguments groups,
        Action<IServiceCollection> services,
        CancellationToken cancellationToken,
        int expected = 0)
    {
        var original = Console.Out;
        var cwd = Environment.CurrentDirectory;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            var exit = await CliTestHost.Run(
                Arguments(groups.Groups),
                services,
                cancellationToken);
            Assert.Equal(expected: expected, actual: exit);
            using var document = JsonDocument.Parse(output.ToString());
            Assert.Equal(
                expected: 1,
                actual: document.RootElement.GetProperty("schemaVersion")
                    .GetInt32());
            Assert.Equal(
                expected: "query free-hours",
                actual: document.RootElement.GetProperty("command")
                    .GetString());
            Assert.Equal(expected: cwd, actual: Environment.CurrentDirectory);

            var scheduleFiles = Directory.EnumerateFiles(
                path: CliTestHost.FixturesDirectory,
                searchPattern: "*schedule_*.json",
                SearchOption.AllDirectories);
            Assert.Empty(scheduleFiles);
            return document.RootElement.Clone();
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private static string Name(JsonElement section)
    {
        var groupElement = section.GetProperty("group");
        var group = groupElement.GetString();
        var parityElement = section.GetProperty("parity");
        var parity = parityElement.GetString();
        var modeElement = section.GetProperty("mode");
        var mode = modeElement.GetString();
        var modeName = mode == nameof(FreeHoursOccupancyMode.WholeGroupAndUnspecializedOptionalLessonsOccupy)
            ? "whole"
            : "every";

        return $"{group}/{parity}/{modeName}";
    }


    private static string[] Arguments(
        string[] groups,
        bool json = true,
        string? dataDirectory = null)
    {
        string[] format = json ? ["--json"] : [];
        var groupOptions = groups.SelectMany(x => new[]
        {
            "--group",
            x,
        });
        return ["query", "free-hours", .. format, .. CliTestHost.UncachedSource(dataDirectory), .. groupOptions];
    }
}
