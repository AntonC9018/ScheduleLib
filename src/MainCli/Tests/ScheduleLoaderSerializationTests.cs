using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ScheduleLib;
using ScheduleLib.Application.Core;
using ScheduleLib.Builders;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.GroupParser;
using ScheduleLib.ScheduleDefaults;

public sealed class ScheduleLoaderSerializationTests
{
    [Theory]
    [InlineData("source")]
    [InlineData("configuration")]
    [InlineData("empty-hash")]
    [InlineData("corrupt-json")]
    [InlineData("teacher-without-contacts")]
    [InlineData("teacher-with-null-contacts")]
    [InlineData("null-teacher-row")]
    [InlineData("group-without-choice-blocs")]
    [InlineData("lesson-without-course")]
    public async Task CacheHitsSkipImportAndChangedIdentityRebuilds(string change)
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var component = new Component();
        var loader = new ScheduleLoader
        {
            CachedPath = CalculateSchedulePath(temp),
            ConfigurationIdentity = "configuration v1",
            Components = [component],
        };
        await loader.Load(CreateContext(), CancellationToken.None);
        Assert.Equal(expected: 1, actual: component.ApplyCount);
        var first = await File.ReadAllBytesAsync(CalculateSchedulePath(temp));
        using (var input = new MemoryStream(first))
        {
            Assert.False(
                string.IsNullOrEmpty((await ScheduleSerializer.Deserialize(input, CancellationToken.None)).Hash));
        }
        var cached = await loader.Load(CreateContext(), CancellationToken.None);
        Assert.Equal(expected: 1, actual: component.ApplyCount);
        var cachedCourse = Assert.Single(cached.Courses);
        Assert.Equal(expected: "Imported course", actual: cachedCourse.FullName);
        Assert.Equal(expected: first, actual: await File.ReadAllBytesAsync(CalculateSchedulePath(temp)));

        switch (change)
        {
            case "source":
            {
                component.Source = "source v2";
                break;
            }
            case "configuration":
            {
                loader.ConfigurationIdentity = "configuration v2";
                break;
            }
            case "empty-hash":
            {
                await ScheduleSerializer.Serialize()
                    .Input(Schedule.Empty)
                    .Output(CalculateSchedulePath(temp))
                    .ExecuteAsync();
                break;
            }
            case "corrupt-json":
            {
                await File.WriteAllTextAsync(path: CalculateSchedulePath(temp), contents: "{corrupt");
                break;
            }
            case "teacher-without-contacts":
            {
                var teacher = Teacher();
                await ReplaceCachedRows(path: CalculateSchedulePath(temp), table: "Teachers", row: teacher);
                break;
            }
            case "teacher-with-null-contacts":
            {
                var teacher = Teacher();
                teacher["Contacts"] = null;
                await ReplaceCachedRows(path: CalculateSchedulePath(temp), table: "Teachers", row: teacher);
                break;
            }
            case "null-teacher-row":
            {
                await ReplaceCachedRows(path: CalculateSchedulePath(temp), table: "Teachers", row: null);
                break;
            }
            case "group-without-choice-blocs":
            {
                var group = GroupWithoutChoiceBlocs();
                await ReplaceCachedRows(path: CalculateSchedulePath(temp), table: "Groups", row: group);
                break;
            }
            case "lesson-without-course":
            {
                var lesson = LessonWithoutCourse();
                await ReplaceCachedRows(path: CalculateSchedulePath(temp), table: "RegularLessons", row: lesson);
                break;
            }
        }
        var rebuilt = await loader.Load(CreateContext(), CancellationToken.None);
        Assert.Equal(expected: 2, actual: component.ApplyCount);
        var rebuiltCourse = Assert.Single(rebuilt.Courses);
        Assert.Equal(expected: "Imported course", actual: rebuiltCourse.FullName);
        await loader.Load(CreateContext(), CancellationToken.None);
        Assert.Equal(expected: 2, actual: component.ApplyCount);

        Assert.Empty(Directory.EnumerateFiles(path: temp.Path, searchPattern: "*.tmp"));
    }

    [Fact]
    public async Task CacheHitRestoresTheScheduleTheColdLoadBuilt()
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var component = new PopulatedComponent();
        var loader = new ScheduleLoader
        {
            CachedPath = CalculateSchedulePath(temp),
            Components = [component],
        };

        var cold = await loader.Load(CreateRemappingContext(), CancellationToken.None);
        var warm = await loader.Load(CreateRemappingContext(), CancellationToken.None);

        Assert.Equal(expected: 1, actual: component.ApplyCount);
        var group = Assert.Single(cold.Groups);
        // The import remaps IA2401 once; a cache hit must not remap the result again.
        Assert.Equal(expected: "IA2402", actual: group.Name);
        Assert.Equal(expected: Language.Ru, actual: group.Language);
        Assert.Equal(expected: new Specialty("Synthetic specialty"), actual: group.Specialty);
        Assert.Equal(expected: 2, actual: group.ChoiceBlocs.Length);
        var teacher = Assert.Single(cold.Teachers);
        Assert.Equal(expected: "teacher@example.com", actual: teacher.Contacts.CorporateEmail);
        var lesson = Assert.Single(cold.WeeklyLessons);
        Assert.Equal(expected: new Alternative("Psihologie"), actual: lesson.Base.Data.Alternative);

        AssertSameSchedule(expected: cold, actual: warm);
    }

    private static void AssertSameChoiceBlocs(ImmutableArray<ChoiceBloc> expected, ImmutableArray<ChoiceBloc> actual)
    {
        Assert.Equal(expected: expected.Length, actual: actual.Length);
        foreach (var (e, a) in expected.Zip(actual))
        {
            Assert.Equal(expected: e.Name, actual: a.Name);
            Assert.Equal(expected: e.Declined, actual: a.Declined);
            Assert.Equal(expected: e.Options.Select(x => x.Value), actual: a.Options.Select(x => x.Value));
            Assert.Equal(expected: e.Options.SelectMany(x => x.Courses), actual: a.Options.SelectMany(x => x.Courses));
        }
    }

    private static void AssertSameSchedule(Schedule expected, Schedule actual)
    {
        Assert.Equal(expected: expected.Groups.Length, actual: actual.Groups.Length);
        for (int i = 0; i < expected.Groups.Length; i++)
        {
            var e = expected.Groups[i];
            var a = actual.Groups[i];
            Assert.Equal(expected: e.Name, actual: a.Name);
            Assert.Equal(expected: e.Grade, actual: a.Grade);
            Assert.Equal(expected: e.GroupNumber, actual: a.GroupNumber);
            Assert.Equal(expected: e.QualificationType, actual: a.QualificationType);
            Assert.Equal(expected: e.Faculty, actual: a.Faculty);
            Assert.Equal(expected: e.AttendanceMode, actual: a.AttendanceMode);
            Assert.Equal(expected: e.Language, actual: a.Language);
            Assert.Equal(expected: e.Specialty, actual: a.Specialty);
            AssertSameChoiceBlocs(expected: e.ChoiceBlocs, actual: a.ChoiceBlocs);
        }

        Assert.Equal(expected: expected.Teachers.Length, actual: actual.Teachers.Length);
        for (int i = 0; i < expected.Teachers.Length; i++)
        {
            var e = expected.Teachers[i];
            var a = actual.Teachers[i];
            Assert.Equal(expected: e.PersonName.FirstName, actual: a.PersonName.FirstName);
            Assert.Equal(expected: e.PersonName.LastName, actual: a.PersonName.LastName);
            Assert.Equal(expected: e.Contacts.PersonalEmail, actual: a.Contacts.PersonalEmail);
            Assert.Equal(expected: e.Contacts.CorporateEmail, actual: a.Contacts.CorporateEmail);
            Assert.Equal(expected: e.Contacts.PhoneNumber, actual: a.Contacts.PhoneNumber);
        }

        Assert.Equal(
            expected: expected.Courses.Select(x => x.Names.ToArray()),
            actual: actual.Courses.Select(x => x.Names.ToArray()));
        // ImmutableArray compares by reference, so compare the elements.
        Assert.Equal(expected: expected.WeeklyLessons.ToArray(), actual: actual.WeeklyLessons.ToArray());
        Assert.Equal(expected: expected.OneTimeLessons.ToArray(), actual: actual.OneTimeLessons.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledOrFailedRebuildKeepsCompleteCache(bool cancel)
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var component = new Component();
        var loader = new ScheduleLoader
        {
            CachedPath = CalculateSchedulePath(temp),
            Components = [component],
        };
        await loader.Load(CreateContext(), CancellationToken.None);
        var previous = await File.ReadAllBytesAsync(CalculateSchedulePath(temp));
        using var cancellation = new CancellationTokenSource();
        component.OnApply = () =>
        {
            if (cancel)
            {
                cancellation.Cancel();
                return;
            }
            throw new IOException("source read failed");
        };
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                loader.Load(
                        CreateContext(),
                        cancellation.Token,
                        bypassCache: true)
                    .AsTask());
        }
        else
        {
            await Assert.ThrowsAsync<IOException>(() => loader.Load(
                    CreateContext(),
                    cancellation.Token,
                    bypassCache: true)
                .AsTask());
        }
        Assert.Equal(expected: previous, actual: await File.ReadAllBytesAsync(CalculateSchedulePath(temp)));
        using var input = new MemoryStream(previous);
        Assert.NotNull(await ScheduleSerializer.Deserialize(input, CancellationToken.None));

        Assert.Empty(Directory.EnumerateFiles(path: temp.Path, searchPattern: "*.tmp"));
        // Cancellation/failure releases the loader's cache lock as well.
        component.OnApply = null;
        await loader.Load(
            CreateContext(),
            CancellationToken.None,
            bypassCache: true);
    }

    /// <summary>
    /// Replaces the rows of one cached table with the single <paramref name="row"/>, keeping the
    /// hash, so only schema validation can reject the result.
    /// </summary>
    private static async Task ReplaceCachedRows(string path, string table, JsonNode? row)
    {
        var text = await File.ReadAllTextAsync(path);
        var root = JsonNode.Parse(text)!.AsObject();
        root[table] = new JsonArray(row);
        await File.WriteAllTextAsync(path: path, contents: root.ToJsonString());
    }

    private static JsonObject Teacher()
    {
        return new()
        {
            ["FirstName"] = new JsonArray(),
            ["LastName"] = new JsonArray("Popescu"),
        };
    }

    private static JsonObject GroupWithoutChoiceBlocs()
    {
        return new()
        {
            ["Name"] = "IA2401",
            ["Language"] = "Ro",
            ["Grade"] = 3,
            ["GroupNumber"] = 1,
            ["QualificationType"] = "Licenta",
            ["Faculty"] = "IA",
            ["AttendanceMode"] = "Zi",
            ["Specialty"] = null,
        };
    }

    private static JsonObject LessonWithoutCourse()
    {
        return new()
        {
            ["DayOfWeek"] = "Monday",
            ["Parity"] = "EveryWeek",
            ["TimeSlot"] = 0,
            ["Period"] = 0,
            ["Groups"] = new JsonArray(),
            ["Teachers"] = new JsonArray(),
            ["Room"] = "1",
            ["Type"] = "Curs",
            ["SubGroup"] = null,
            ["Specialization"] = null,
        };
    }

    private static ScheduleImportContext CreateContext()
    {
        return ScheduleImportContext.Create(new()
        {
            DayNameProvider = new(),
            CourseNameUnifierConfig = Config.CourseNameUnifier,
            ParserFactory = new(new()),
        });
    }

    private static ScheduleImportContext CreateRemappingContext()
    {
        var context = CreateContext();
        var remappings = new Remappings();
        remappings.GroupNameRemappings.Add(key: "IA2401", value: "IA2402");
        remappings.GroupNameRemappings.Add(key: "IA2402", value: "IA2403");
        context.Schedule.UseRemappings(remappings);
        context.Schedule.GroupParseContext = GroupParseContext.Create(new()
        {
            CurrentStudyYear = new(2025),
        });
        return context;
    }

    private sealed class PopulatedComponent : IScheduleLoaderComponent
    {
        public int ApplyCount { get; private set; }

        public ValueTask Hash(IncrementalHash hasher, CancellationToken cancellationToken)
        {
            byte[] data = Encoding.UTF8.GetBytes("populated v1");
            hasher.AppendData(data);
            return ValueTask.CompletedTask;
        }

        public ValueTask Apply(ScheduleImportContext context, CancellationToken cancellationToken)
        {
            ApplyCount++;
            var s = context.Schedule;
            var group = s.Group("IA2401");
            group.Model.Language = Language.Ru;
            group.Model.Specialty = new("Synthetic specialty");
            var teacher = s.Teacher("Ion Popescu");
            teacher.Contacts(new()
            {
                CorporateEmail = "teacher@example.com",
                PhoneNumber = "+37300000000",
            });

            var lesson = s.RegularLesson();
            var course = s.Course("Elective course");
            lesson.Course(course);
            lesson.Group(group.Id);
            lesson.Teacher(teacher.Id);
            lesson.TimeSlot(new(0));
            lesson.DayOfWeek(DayOfWeek.Monday);
            lesson.Alternative(new("Psihologie"));

            var config = new ImplicitSplitConfigBuilder();
            config.Scope(scope =>
            {
                scope.ChoiceBloc("Humanities", bloc => bloc.Option("Psihologie"));
                scope.ChoiceBloc("Module", bloc =>
                {
                    bloc.Option("Pedagogy", "Elective course");
                    bloc.CanDecline("No pedagogy");
                });
            });
            s.ImplicitSplitConfig = config.Build();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Component : IScheduleLoaderComponent
    {
        public string Source { get; set; } = "source v1";

        public int ApplyCount { get; private set; }

        public Action? OnApply { get; set; }

        public ValueTask Hash(IncrementalHash hasher, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var incrementalHash = hasher;
            byte[] data = Encoding.UTF8.GetBytes(Source);
            incrementalHash.AppendData(data);
            return ValueTask.CompletedTask;
        }

        public ValueTask Apply(ScheduleImportContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ApplyCount++;
            OnApply?.Invoke();
            context.Schedule.Course("Imported course");
            return ValueTask.CompletedTask;
        }
    }

    private static string CalculateSchedulePath(TestTempDirectory temp) =>
        Path.Combine(temp.Path, "schedule.json");
}
