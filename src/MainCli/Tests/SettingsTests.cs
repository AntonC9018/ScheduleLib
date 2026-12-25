using System.Diagnostics;
using System.Text.Json;
using Anton.Utilities.Building;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.Layers;
using Anton.Utilities.Layers.Json;
using Anton.Utilities.ScopedConfigs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ScheduleLib;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;
using ScheduleLib.Cli;
using ScheduleLib.OnlineRegistry;

public sealed class SettingsTests
{
    [Fact]
    public async Task LabSubGroupMergeSettingIsOptInGlobalAndUsesUserProjectLayering()
    {
        using var files = new SettingsFixture();
        var defaults = await files.Load(new());
        var global = defaults.GetGlobal(ScheduleDerivationConfig.Key);
        bool? condition = global!.AutoMergeLabSubGroups;
        Assert.False(condition);

        await files.User(
            """{"schemaVersion":1,"defaults":{"ScheduleDerivationConfig":{"autoMergeLabSubGroups":true}}}""");
        await files.Project(
            """{"schemaVersion":1,"defaults":{"ScheduleDerivationConfig":{"autoMergeLabSubGroups":null}}}""");
        var settings = await files.Load(new()
        {
            Profile = TestProfiles.Owner,
        });
        var global2 = settings.GetGlobal(ScheduleDerivationConfig.Key);
        bool? condition2 = global2!.AutoMergeLabSubGroups;
        Assert.True(condition2);
        await using (var scope = await files.OpenScope<ScheduleDerivationOptions>(TestProfiles.Owner))
        {
            Assert.True(scope.Handler.AutoMergeLabSubGroups);
        }
        await files.Project(
            """{"schemaVersion":1,"defaults":{"ScheduleDerivationConfig":{"autoMergeLabSubGroups":false}}}""");
        var overridden = await files.Load(new()
        {
            Profile = TestProfiles.OtherTeacher,
        });
        var global3 = overridden.GetGlobal(ScheduleDerivationConfig.Key);
        bool? condition3 = global3!.AutoMergeLabSubGroups;
        Assert.False(condition3);
    }

    [Theory]
    [InlineData(
        "{\"schemaVersion\":1,\"profiles\":{\"Curmanschii Anton\":{\"ScheduleDerivationConfig\":{\"autoMergeLabSubGroups\":true}}}}")]
    [InlineData(
        "{\"schemaVersion\":1,\"operations\":{\"profiles\":{\"Curmanschii Anton\":[{\"operation\":\"reset\",\"key\":\"ScheduleDerivationConfig\"}]}}}")]
    public async Task GlobalLabMergeSettingRejectsProfileOverrides(string document)
    {
        using var files = new SettingsFixture();
        await files.Project(document);
        var error = await Assert.ThrowsAsync<JsonException>(() => files.Load(new()));
        Assert.Contains(expectedSubstring: "global", actualString: error.Message);
    }

    [Fact]
    public async Task AttendanceWorkbookComesFromProfileInsteadOfPersonalCodedPath()
    {
        using var files = new SettingsFixture();
        var defaults = await files.Load(new()
        {
            Profile = TestProfiles.Owner,
        });
        Assert.Empty(defaults.Get(LessonAttendanceConfig.Key)?.Sources ?? []);

        await files.Project(
            """
            {"schemaVersion":1,"profiles":{"Curmanschii Anton":{"LessonAttendanceConfig":{
            "sources":[{"filePath":"private-attendance.xlsx","repeatedCourseBehavior":"Error","cellValueFormat":"IgnoreGrade"}]}}}}
            """);
        var settings = await files.Load(new()
        {
            Profile = TestProfiles.Owner,
        });
        var get = settings.Get(LessonAttendanceConfig.Key);
        IEnumerable<LessonAttendanceSource> collection = get!.Sources;
        var source = Assert.Single(collection);

        Assert.Equal(
            expected: Path.Combine(
                files.Root,
                "project",
                "private-attendance.xlsx"),
            actual: source.FilePath);
    }

    [Theory]
    [InlineData("Visnevschi Vlada")]
    [InlineData("Pugaci Diana")]
    [InlineData("Tretiacova Elizaveta")]
    [InlineData("Plesca Natalia")]
    public async Task RegistryAnalysisTeachersHaveSeparateSelectableProfiles(string teacher)
    {
        using var files = new SettingsFixture();
        var settings = await files.Load(new()
        {
            Profile = teacher,
        });
        Assert.Contains(teacher, settings.Profiles);
        Assert.Equal(expected: teacher, actual: settings.Profile);
        ExtraLessonInstanceAction? expected2 = ExtraLessonInstanceAction.LeaveAlone;
        var get = settings.Get(RegistryConfig.Key);
        var actual2 = get!.ExtraLessonInstanceAction;
        Assert.Equal(expected: expected2, actual: actual2);
        await using var scope = await files.OpenScope<TeacherLayerConfig>(teacher);
        Assert.Equal(
            expected: teacher,
            actual: scope.Handler.RequireTeacherName().ToString());
    }

    [Fact]
    public async Task LayersResolveTypedValuesAndReachOperationalDataProvider()
    {
        using var files = new SettingsFixture();
        await files.User(
            """
            {"schemaVersion":1,"defaults":{"GoogleCalendarConfig":{"calendarName":"user","credentials":{"credentialsPath":"user-tokens"}}},
            "profiles":{"Curmanschii Anton":{"GoogleCalendarConfig":{"calendarName":"user-profile"}}}}
            """);
        await files.Project(
            """
            {"schemaVersion":1,"defaults":{"GoogleCalendarConfig":{"calendarName":"project"}},
            "profiles":{"Curmanschii Anton":{"GoogleCalendarConfig":{"calendarName":"project-profile"}}}}
            """);
        var global = await files.Load(new());
        string expected4 = "project";
        var get = global.Get(GoogleCalendarConfig.Key);
        string? actual3 = get!.CalendarName;
        Assert.Equal(expected: expected4, actual: actual3);

        string expected5 = Path.Combine(
            files.Root,
            "user",
            "user-tokens");
        var get2 = global.Get(GoogleCalendarConfig.Key);
        string? actual4 = get2!.Credentials!.CredentialsPath;
        Assert.Equal(
            expected: expected5,
            actual: actual4);
        var teacher = await files.Load(new()
        {
            Profile = TestProfiles.Owner,
        });
        string expected6 = "project-profile";
        var get3 = teacher.Get(GoogleCalendarConfig.Key);
        string? actual5 = get3!.CalendarName;
        Assert.Equal(expected: expected6, actual: actual5);
        var cli = await files.Load(
            new()
            {
                Profile = TestProfiles.Owner,
            },
            new()
            {
                CalendarName = "CLI",
            });
        string expected7 = "CLI";
        var get4 = cli.Get(GoogleCalendarConfig.Key);
        string? actual6 = get4!.CalendarName;
        Assert.Equal(expected: expected7, actual: actual6);
        IEnumerable<string> expected3 = new[]
        {
            "code defaults",
            "user defaults",
            "project settings",
            "user profile: Curmanschii Anton",
            "project profile: Curmanschii Anton",
            "CLI arguments",
        };
        var inspect = cli.Inspect("GoogleCalendarConfig.calendarName");
        var iReadOnlyList =
            inspect.Sources;
        Func<SettingsSource, string> selector = x => x.Name;
        var actual2 = iReadOnlyList.Select(selector);
        Assert.Equal(
            expected: expected3,
            actual: actual2);
        await using var scope = await files.OpenScope<DataProvider>(TestProfiles.Owner);
        string expected8 = "project-profile";
        var get5 = scope.Handler.Get<GoogleCalendarConfig>();
        string? actual7 = get5!.CalendarName;
        Assert.Equal(
            expected: expected8,
            actual: actual7);
        Assert.Equal(
            expected: "project-profile",
            actual: scope.Services.GetRequiredService<DataProvider<BuiltGoogleCalendarConfig>>()
                .Get()!.CalendarName);
        Assert.Equal(
            expected: TestProfiles.Owner,
            actual: scope.Services.GetRequiredService<TeacherLayerConfig>()
                .RequireTeacherName()
                .ToString());
        // Selecting another teacher uses that teacher's path, rather than reusing the first teacher's settings.
        await using var other = await files.OpenScope<DataProvider>(TestProfiles.OtherTeacher);

        Assert.Null(other.Handler.Get<GoogleDriveConfig>());
        string expected9 = "project";
        var get6 = other.Handler.Get<GoogleCalendarConfig>();
        string? actual8 = get6!.CalendarName;
        Assert.Equal(
            expected: expected9,
            actual: actual8);
    }

    [Fact]
    public async Task NullInheritanceKeyedMergingAndDefiningFilePaths()
    {
        using var files = new SettingsFixture();
        await files.User(
            """
            {"schemaVersion":1,"defaults":{"DeadlinesExcelConfig":{"lessonDelayLimit":8,"goodColor":"Blue"},
            "GoogleCalendarConfig":{"calendarName":"user"},"LessonAttendanceConfig":{"sources":[{"filePath":"shared.xlsx","cellValueFormat":"IgnoreGrade"}]}}}
            """);
        await files.Project(
            """
            {"schemaVersion":1,"defaults":{"DeadlinesExcelConfig":{"lessonDelayLimit":null},"GoogleCalendarConfig":{"calendarName":null},
            "LessonAttendanceConfig":{"sources":[{"filePath":"../user/shared.xlsx","repeatedCourseBehavior":"Error"},{"filePath":"new.xlsx"}]},
            "LessonTopicsConfig":{"sources":[{"$type":"ManifestLessonTopicSourceDefinition","path":"topics"}]}}}
            """);
        var settings = await files.Load(new());
        string expected2 = "user";
        var get = settings.Get(GoogleCalendarConfig.Key);
        string? actual2 = get!.CalendarName;
        Assert.Equal(expected: expected2, actual: actual2);
        int expected3 = 8;
        var get2 = settings.Get(DeadlinesExcelConfig.Key);
        int? actual3 = get2!.LessonDelayLimit;
        Assert.Equal(expected: expected3, actual: actual3);
        System.Drawing.Color? expected4 = System.Drawing.Color.Blue;
        var get3 = settings.Get(DeadlinesExcelConfig.Key);
        var actual4 = get3!.GoodColor;
        Assert.Equal(expected: expected4, actual: actual4);
        var attendance = settings.Get(LessonAttendanceConfig.Key)!;
        Assert.Equal(expected: 2, actual: attendance.Sources.Count);
        var shared = Assert.Single(
            attendance.Sources.Where(x => x.FilePath
                == Path.Combine(
                    files.Root,
                    "user",
                    "shared.xlsx")));
        Assert.Equal(expected: "IgnoreGrade", actual: shared.CellValueFormat.ToString());
        Assert.Equal(expected: "Error", actual: shared.RepeatedCourseBehavior.ToString());
        Assert.Contains(
            attendance.Sources,
            x => x.FilePath
                == Path.Combine(
                    files.Root,
                    "project",
                    "new.xlsx"));
        var get4 = settings.Get(LessonTopicsConfig.Key);
        IEnumerable<LessonTopicSourceDefinition> collection = get4!.Sources;
        Predicate<LessonTopicSourceDefinition> filter = x => x is ManifestLessonTopicSourceDefinition manifest
            && manifest.Path
            == Path.Combine(
                files.Root,
                "project",
                "topics");
        Assert.Contains(
            collection,
            filter);
    }

    [Fact]
    public async Task NearestProjectAndExplicitDirectoryWithoutFilePreserveCwd()
    {
        using var files = new SettingsFixture();
        await files.Project("""{"schemaVersion":1}""");
        var nested = Path.Combine(
            files.Root,
            "project",
            "nested");
        string path2 = Path.Combine(nested, "child");
        Directory.CreateDirectory(path2);
        await File.WriteAllTextAsync(
            path: Path.Combine(nested, CliSettings.FileName),
            contents: """{"schemaVersion":1}""");
        var cwd = Environment.CurrentDirectory;
        using var host = new SettingsHost(new(
            InvocationDirectory: Path.Combine(nested, "child"),
            UserFile: files.UserFile));
        var nearest = await host.Load(new());
        Assert.Equal(expected: nested, actual: nearest.ProjectDirectory);
        var explicitRoot = await host.Load(new()
        {
            Project = "../../user",
        });

        Assert.Equal(
            expected: Path.Combine(
                files.Root,
                "project",
                "user"),
            actual: explicitRoot.ProjectDirectory);
        Assert.Equal(expected: cwd, actual: Environment.CurrentDirectory);
    }

    [Theory]
    [InlineData(
        "{\"schemaVersion\":1,\"defaults\":{\"RegistryConfig\":{\"commandProcessingConfig\":{\"unknown\":[]}}}}",
        typeof(CliSettings.InvalidSettingsBlockValueException))]
    [InlineData(
        "{\"schemaVersion\":1,\"defaults\":{\"LessonTopicsConfig\":{\"fallbackProviders\":[{\"lessonType\":\"Lab\",\"provider\":{}}]}}}",
        typeof(CliSettings.InvalidSettingsBlockValueException))]
    [InlineData("{\"schemaVersion\":2}", typeof(CliSettings.UnsupportedSettingsSchemaVersionException))]
    [InlineData("{\"schemaVersion\":1,\"schemaVersion\":1}", typeof(CliSettings.InvalidSettingsJsonException))]
    [InlineData("{\"schemaVersion\":1,\"defaults\":{\"RegistryLessonFilterConfig\":{\"skipAttendance\":999}}}",
        typeof(CliSettings.InvalidSettingsBlockValueException))]
    [InlineData("{\"schemaVersion\":1,\"unknown\":true}", typeof(CliSettings.UnsupportedSettingsKeyInFileException))]
    [InlineData("{\"schemaVersion\":1,\"defaults\":{\"StudyYearOptions\":{}}}",
        typeof(CliSettings.UnsupportedSettingsBlockException))]
    [InlineData("{\"schemaVersion\":1,\"defaults\":{\"GoogleCalendarConfig\":{\"calendarNmae\":null}}}",
        typeof(CliSettings.UnsupportedSettingsMemberException))]
    [InlineData("{\"schemaVersion\":1,\"defaults\":{\"GoogleCalendarConfig\":{\"calendarName\":10}}}",
        typeof(CliSettings.InvalidSettingsBlockValueException))]
    [InlineData("{\"schemaVersion\":1,\"defaults\":{\"TeacherLayerConfig\":{}}}",
        typeof(CliSettings.UnsupportedSettingsBlockException))]
    [InlineData("{\"schemaVersion\":1,\"profiles\":{\"Other teacher\":{}}}",
        typeof(CliSettings.UnknownSettingsProfileException))]
    [InlineData(
        "{\"schemaVersion\":1,\"profiles\":{\"Curmanschii Anton\":{\"GoogleCalendarConfig\":{\"unknown\":true}}}}",
        typeof(CliSettings.UnsupportedSettingsMemberException))]
    [InlineData(
        "{\"schemaVersion\":1,\"defaults\":{\"MoodleConfig\":{\"credentials\":{\"$type\":\"ValueCredentialsSource\",\"value\":{\"password\":\"secret\"}}}}}",
        typeof(CliSettings.InlineSettingsSecretsUnsupportedException))]
    public async Task InvalidSettingsFailBeforeExecution(string document, Type failureType)
    {
        using var files = new SettingsFixture();
        await files.Project(document);
        await Assert.ThrowsAsync(failureType, () => files.Load(new()));
    }

    [Fact]
    public async Task ItemRemovalNeedsOnlyTheKey()
    {
        using var files = new SettingsFixture();
        var selection = new SettingsArguments
        {
            Profile = TestProfiles.Owner,
        };
        var before = await files.Load(selection);
        Assert.Contains(LessonType.Lab, FallbackTypes(before));

        await files.Project(
            """{"schemaVersion":1,"operations":{"profiles":{"Curmanschii Anton":[{"operation":"remove","key":"LessonTopicsConfig.fallbackProviders","item":{"lessonType":"Lab"}}]}}}""");
        var after = await files.Load(selection);
        Assert.DoesNotContain(LessonType.Lab, FallbackTypes(after));

        static IEnumerable<LessonType> FallbackTypes(ResolvedSettings settings)
        {
            return settings.Get(LessonTopicsConfig.Key)!.FallbackProviders
                .Select(x => x.LessonType);
        }
    }

    [Fact]
    public async Task ANegativeLessonDelayLimitIsRefused()
    {
        using var files = new SettingsFixture();
        await files.Project(
            """{"schemaVersion":1,"profiles":{"Curmanschii Anton":{"DeadlinesExcelConfig":{"lessonDelayLimit":-1}}}}""");
        await using var scope = await files.OpenScope<DataProvider<BuiltDeadlinesExcelConfig>>(TestProfiles.Owner);

        var exception = Assert.Throws<InvalidValuesException>(() => scope.Handler.Get());

        Assert.Contains(
            expectedSubstring: nameof(DeadlinesExcelConfig.LessonDelayLimit),
            actualString: exception.Message);
    }

    [Fact]
    public async Task CodeProfileSettingsOverrideProjectDefaults()
    {
        using var files = new SettingsFixture();
        await files.Project(
            """{"schemaVersion":1,"defaults":{"RegistryLessonFilterConfig":{"skipAttendance":"Zi"}}}""");
        var global = await files.Load(new());
        Assert.Equal(
            expected: "Zi",
            actual: global.Get(RegistryLessonFilterConfig.Key)!.SkipAttendance
                .ToString());
        var teacher = await files.Load(new()
        {
            Profile = "Iatasina Tamara",
        });
        Assert.Equal(
            expected: "FrecventaRedusa",
            actual: teacher.Get(RegistryLessonFilterConfig.Key)!.SkipAttendance
                .ToString());
    }

    [Fact]
    public async Task RootLoadsReadTheRootTreeWithoutChangingIt()
    {
        static int CountNodes(MutableNode node) => 1 + node.ChildNodes.Sum(CountNodes);

        using var files = new SettingsFixture();
        await files.Project(
            """{"schemaVersion":1,"defaults":{"GoogleCalendarConfig":{"calendarName":"project"}}}""");
        using var run = new CliRun();
        var services = new ServiceCollection();
        CliServices.Configure(services, run);
        await using var root = AppConfiguration.BuildServiceProvider(services);
        AppConfiguration.ConfigureLayeredConfig(root);
        var tree = root.GetRequiredService<TreeBuilder>();
        var nodes = CountNodes(tree.BaseNode);
        var loader = root.GetRequiredService<SettingsLoader>();
        var project = Path.Combine(files.Root, "project");

        var defaults = await loader.Load(new(ProjectPath: project), CancellationToken.None);
        var teacher = await loader.Load(
            new(
                ProjectPath: project,
                Profile: "Iatasina Tamara",
                CalendarName: "cli"),
            CancellationToken.None);

        Assert.Same(expected: tree, actual: defaults.Tree);
        Assert.Same(expected: tree, actual: teacher.Tree);
        Assert.Equal(expected: nodes, actual: CountNodes(tree.BaseNode));
        var defaultCalendar = defaults.Get(GoogleCalendarConfig.Key)!.CalendarName;
        var teacherCalendar = teacher.Get(GoogleCalendarConfig.Key)!.CalendarName;
        Assert.Equal(expected: "project", actual: defaultCalendar);
        Assert.Equal(expected: "cli", actual: teacherCalendar);
    }

    [Fact]
    public async Task InspectionRedactsExistingCodeSecrets()
    {
        using var files = new SettingsFixture();
        var settings = await files.Load(new());
        settings.Tree.Defaults.Moodle()
            .ConfigureValue(x =>
                x.Credentials = new ScheduleLib.Scraping.Common.Config.ValueCredentialsSource
                {
                    Value = new()
                    {
                        Login = "user",
                        Password = "never-print-this",
                    },
                });
        var inspected = settings.Inspect("MoodleConfig").Value!
            .ToJsonString();
        Assert.DoesNotContain(expectedSubstring: "never-print-this", actualString: inspected);
        Assert.Contains(expectedSubstring: "[redacted]", actualString: inspected);
    }

    [Fact]
    public async Task DesktopSerializerContractRemainsUnchanged()
    {
        using var files = new SettingsFixture();
        var settings = await files.Load(new());
        var services = new ServiceCollection();
        services.AddConfigsServices();
        services.AddOnlineRegistry();
        using var provider = services.BuildServiceProvider();
        var json = provider.GetRequiredService<IOptionsMonitor<JsonSerializerOptions>>()
            .Get(LayerSerializer.OptionsName);
        Assert.Null(json.PropertyNamingPolicy);
        Assert.Equal(
            expected: System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip,
            actual: json.UnmappedMemberHandling);
        var tree = provider.GetRequiredService<TreeBuilder>();
        tree.Defaults.GoogleCalendar()
            .ConfigureValue(x =>
            {
                var googleCalendarConfig = x;
                googleCalendarConfig.CalendarName = "desktop";
            });
        using var output = new MemoryStream();
        await provider.GetRequiredService<LayerSerializer>()
            .SerializeValues([tree.BaseNode], output);
        using var document = JsonDocument.Parse(output.ToArray());
        Assert.Equal(
            expected: "desktop",
            actual: document.RootElement[0].GetProperty("GoogleCalendarConfig")
                .GetProperty("CalendarName")
                .GetString());
        bool condition = document.RootElement[0].TryGetProperty("$LayerName", out _);
        Assert.True(condition);
    }

    [Fact]
    public async Task FreshProcessConfigIsCleanJsonWithoutScheduleData()
    {
        using var files = new SettingsFixture();
        await files.Project(
            """{"schemaVersion":1,"defaults":{"GoogleCalendarConfig":{"calendarName":"fresh-process"}}}""");
        var assembly = typeof(CliHost).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.Combine(files.Root, "project"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(assembly);
        foreach (var argument in new[]
                 {
                     "config",
                     "get",
                     "GoogleCalendarConfig.calendarName",
                     "--project",
                     ".",
                     "--calendar-name",
                     "CLI-process",
                     "--json",
                 })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(expected: 0, actual: process.ExitCode);
        Assert.Equal(expected: "", actual: await stderr);
        using var document = JsonDocument.Parse(await stdout);
        Assert.Equal(
            expected: "CLI-process",
            actual: document.RootElement.GetProperty("data")
                .GetProperty("value")
                .GetString());
        Assert.Equal(
            expected: "config get",
            actual: document.RootElement.GetProperty("command")
                .GetString());

        Assert.Equal(
            expected: new[]
            {
                CliSettings.FileName,
            },
            actual: Directory.GetFiles(Path.Combine(files.Root, "project"))
                .Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(
        new[]
        {
            "config",
            "get",
            "--json",
        },
        2)]
    [InlineData(
        new[]
        {
            "query",
            "lessons",
            "--json",
            "--calendar-name",
            "irrelevant",
        },
        2)]
    public async Task MissingAndIrrelevantArgumentsProduceVersionedJsonErrors(string[] arguments, int expected)
    {
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            Assert.Equal(expected: expected, actual: await CliHost.Run(arguments));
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

    [Fact]
    public async Task UnexpectedFailureBeforeInvocationRetainsExitOne()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            Assert.Equal(
                expected: 1,
                actual: await CliTestHost.Run(
                    ["config", "profiles", "--json"],
                    runner: runner =>
                    {
                        runner.Configure(builder =>
                        {
                            builder.UseMiddleware(
                                (_, _) => throw new InvalidOperationException("startup failure"),
                                CommandDotNet.Execution.MiddlewareSteps.InvokeCommand - 2);
                        });
                    }));
            using var document = JsonDocument.Parse(output.ToString());
            Assert.Equal(
                expected: 1,
                actual: document.RootElement.GetProperty("exitCode")
                    .GetInt32());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task ExportUsesExplicitProjectRootForItsDefaultOutput()
    {
        using var files = new SettingsFixture();
        var project = Path.Combine(files.Root, "project");
        var original = Console.Out;
        var cwd = Environment.CurrentDirectory;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            Assert.Equal(
                expected: 0,
                actual: await new SettingsFixtureExport().TeachersExcel(
                    new()
                    {
                        DataDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures"),
                        NoCache = true,
                    },
                    new(),
                    new()
                    {
                        Json = true,
                    },
                    settings: new()
                    {
                        Project = project,
                    }));
            using var document = JsonDocument.Parse(output.ToString());
            var directory = document.RootElement.GetProperty("data")
                .GetProperty("outputDirectory")
                .GetString()!;
            string combine = Path.Combine(project, "output");
            string expectedStartString2 = combine + Path.DirectorySeparatorChar;
            string actualString2 = directory;
            Assert.StartsWith(expectedStartString: expectedStartString2, actualString: actualString2);
            string path = Path.Combine(directory, "all-teachers.xlsx");
            bool condition = File.Exists(path);
            Assert.True(condition);
            Assert.Equal(expected: cwd, actual: Environment.CurrentDirectory);
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task ConcurrentAtomicReplacementsAndSettingsReadsUseCompleteSnapshots()
    {
        using var files = new SettingsFixture();
        var path = Path.Combine(
            files.Root,
            "project",
            CliSettings.FileName);
        // Large valid documents keep asynchronous readers active while publication replaces
        // the path. On Windows this also exercises delete sharing on the open reader.
        var value = new string('x', 1024 * 1024);
        var before = JsonSerializer.Serialize(
            new
            {
                schemaVersion = 1,
                defaults = new { GoogleCalendarConfig = new { calendarName = value } },
            });
        var after = JsonSerializer.Serialize(
            new
            {
                schemaVersion = 1,
                defaults = new { GoogleCalendarConfig = new { calendarName = $"replacement{value}" } },
            });
        await files.Project(before);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        async Task Read()
        {
            for (var i = 0; i < 8; i++)
            {
                var settings = await files.Load(new(), cancellationToken: deadline.Token);
                Assert.Contains(
                    settings.Get(GoogleCalendarConfig.Key)!.CalendarName,
                    new[]
                    {
                        value,
                        $"replacement{value}",
                    });
            }
        }

        var readers = Enumerable.Range(start: 0, count: 4)
            .Select(_ => Read())
            .ToArray();
        for (var i = 0; i < 8; i++)
        {
            await AtomicFile.Publish(
                path,
                async (stream, token) =>
                {
                    using var writer = new StreamWriter(stream, leaveOpen: true);
                    await writer.WriteAsync((i % 2 == 0 ? after : before).AsMemory(), token);
                    await writer.FlushAsync(token);
                },
                deadline.Token);
        }
        await Task.WhenAll(readers);
    }

    [Fact]
    public async Task LessonChangesConfigLoadsPerTeacherOverlaysAndDeduplicatesById()
    {
        using var files = new SettingsFixture();
        await files.User(
            """
            {
              "schemaVersion": 1,
              "profiles": {
                "Curmanschii Anton": {
                  "LessonChangesConfig": {
                    "changes": [
                      {
                        "id": "move-week1",
                        "kind": "Reschedule",
                        "match": { "course": "Synthetic course", "group": "IA2403", "lessonType": "Lab", "date": "2026-09-01" },
                        "to": { "date": "2026-09-03" }
                      }
                    ]
                  }
                }
              }
            }
            """);
        await files.Project(
            """
            {
              "schemaVersion": 1,
              "profiles": {
                "Curmanschii Anton": {
                  "LessonChangesConfig": {
                    "changes": [
                      {
                        "id": "move-week1",
                        "kind": "Reschedule",
                        "match": { "course": "Synthetic course", "group": "IA2403", "lessonType": "Lab", "date": "2026-09-01" },
                        "to": { "date": "2026-09-04", "time": "11:30:00" }
                      },
                      {
                        "id": "skip-week2",
                        "kind": "Skip",
                        "match": { "course": "Synthetic course", "group": "IA2403", "lessonType": "Lab", "date": "2026-09-08" }
                      }
                    ]
                  }
                }
              }
            }
            """);

        var settings = await files.Load(new()
        {
            Profile = TestProfiles.Owner,
        });
        settings.Validate();
        var config = settings.Get(LessonChangesConfig.Key);
        Assert.NotNull(config);
        Assert.Equal(expected: 2, actual: config.Changes.Count);

        var moved = Assert.Single(config.Changes, change => change.Id == "move-week1");
        Assert.Equal(
            expected: new DateOnly(
                year: 2026,
                month: 9,
                day: 4),
            actual: moved.To!.Date);
        Assert.Equal(
            expected: new TimeOnly(
                hour: 11,
                minute: 30),
            actual: moved.To.Time);

        var skipped = Assert.Single(config.Changes, change => change.Id == "skip-week2");
        Assert.Equal(expected: LessonChangeKind.Skip, actual: skipped.Kind);
    }

    [Theory]
    [InlineData(
        """{ "id": "empty-match", "kind": "Skip", "match": {} }""",
        "empty-match")]
    [InlineData(
        """{ "id": "skip-with-to", "kind": "Skip", "match": { "course": "C" }, "to": { "date": "2026-09-03" } }""",
        "skip-with-to")]
    [InlineData(
        """{ "id": "bulk-with-time", "kind": "Reschedule", "match": { "course": "C" }, "matchMultiple": true, "to": { "date": "2026-09-03", "time": "11:30:00" } }""",
        "bulk-with-time")]
    public async Task LessonChangesConfigValidationRejectsInvalidRulesDuringSettingsValidate(
        string invalidRuleJson,
        string expectedRuleId)
    {
        using var files = new SettingsFixture();
        await files.Project(
            $$"""
              {
                "schemaVersion": 1,
                "profiles": {
                  "Curmanschii Anton": {
                    "LessonChangesConfig": {
                      "changes": [
                        {{invalidRuleJson}}
                      ]
                    }
                  }
                }
              }
              """);

        var error = await Assert.ThrowsAsync<ResolvedSettings.SettingsBlockResolutionException>(() =>
            files.Load(new()
            {
                Profile = TestProfiles.Owner,
            }));
        Assert.Contains(
            expectedSubstring: expectedRuleId,
            actualString: error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidEditIsNotSavedToARelativeUserFile()
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var locations = new SettingsLocations(InvocationDirectory: temp.Path, UserFile: "user.json");
        using var host = new SettingsHost(locations);
        var edit = new SettingsEditRequest(
            new(Profile: TestProfiles.Owner),
            SettingsScope.User,
            Key: "LessonChangesConfig.changes",
            Value: """[{"kind":"Skip","match":{}}]""",
            Unset: false);

        await Assert.ThrowsAsync<ResolvedSettings.SettingsBlockResolutionException>(() =>
            host.Editor.Edit(edit, CancellationToken.None));

        Assert.Equal(expected: Path.Combine(temp.Path, "user.json"), actual: locations.UserFile);
        Assert.False(File.Exists(locations.UserFile));
    }

    private sealed class SettingsFixtureExport : ExportFixture
    {
        protected override void ConfigureServices(IServiceCollection services)
        {
            services.Configure<ScheduleSourceLoaderOptions>(x =>
            {
                var
                    loaderOptions = x;
                loaderOptions.EnrichWithFullNames = false;
            });
            services.Configure<ScheduleLib.Dates.StudyYearOptions>(x =>
            {
                x.StudyYear = new(2025);
                x.Semester = ScheduleLib.Dates.Semester.Sem2;
            });
        }
    }

    private sealed class SettingsFixture : IDisposable
    {
        private readonly TestTempDirectory _temp = new("schedulelib-tests");
        private readonly SettingsHost _host;

        public string Root => _temp.Path;

        public string UserFile
        {
            get
            {
                return Path.Combine(
                    Root,
                    "user",
                    CliSettings.FileName);
            }
        }

        public SettingsFixture()
        {
            string path = Path.Combine(Root, "user");
            Directory.CreateDirectory(path);
            string path2 = Path.Combine(Root, "project");
            Directory.CreateDirectory(path2);
            _host = new(new(InvocationDirectory: path2, UserFile: UserFile));
            string path3 = Path.Combine(
                Root,
                "project",
                "user");
            Directory.CreateDirectory(
                path3);
        }

        public Task User(string value) => File.WriteAllTextAsync(path: UserFile, contents: value);

        public Task Project(string value)
        {
            string path2 = Path.Combine(
                Root,
                "project",
                CliSettings.FileName);
            string contents2 = value;
            var writeAllText = File.WriteAllTextAsync(
                path: path2,
                contents: contents2);
            return writeAllText;
        }

        public Task<ResolvedSettings> Load(
            SettingsArguments arguments,
            ConfigOverrideArguments? overrides = null,
            CancellationToken cancellationToken = default)
        {
            return _host.Load(
                arguments,
                overrides,
                cancellationToken);
        }

        public ValueTask<PlannedScope<THandler>> OpenScope<THandler>(string teacher)
            where THandler : class
        {
            return _host.OpenScope<THandler>(new()
            {
                Profile = teacher,
            });
        }

        public void Dispose()
        {
            _host.Dispose();
            _temp.Dispose();
        }
    }
}
