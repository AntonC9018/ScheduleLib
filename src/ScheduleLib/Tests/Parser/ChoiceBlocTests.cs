using System.Collections.Immutable;
using ScheduleLib.Builders;
using ScheduleLib.Parsing.GroupParser;

namespace ScheduleLib.ParserTests;

public sealed class ChoiceBlocTests
{
    private const string Mobile = "Dezvoltarea aplicațiilor mobile";
    private const string MobileAlias = "Aplicații mobile";
    private const string Audio = "Design audio și efecte vizuale";
    private const string Networks = "Securitatea rețelelor";
    private const string VirtualReality = "Realitate virtuală și augmentată";
    private const string Group = "IA2401";

    private readonly record struct LessonSpec(
        string CourseName,
        string? Specialization = null,
        string? Alternative = null);

    private static ScheduleBuilder CreateBuilder(ImplicitSplitConfig? config)
    {
        var builder = new ScheduleBuilder
        {
            ImplicitSplitConfig = config,
            GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            }),
        };
        builder.EnableLookupModule();
        return builder;
    }

    private static ImplicitSplitConfig ThirdYear(Action<ImplicitSplitScopeBuilder> configure)
    {
        var builder = new ImplicitSplitConfigBuilder();
        builder.Scope(scope =>
        {
            scope.Grade = new(3);
            scope.Faculty = new("IA");
            configure(scope);
        });
        return builder.Build();
    }

    private static ImplicitSplitConfig TwoBlocs { get; } = ThirdYear(scope =>
    {
        scope.ChoiceBloc("Bloc 1", bloc =>
        {
            bloc.Option(Mobile, Mobile);
            bloc.Option(Audio, Audio);
        });
        scope.ChoiceBloc("Bloc 2", bloc =>
        {
            bloc.Option(Networks, Networks);
            bloc.Option(VirtualReality, VirtualReality);
        });
    });

    private static Schedule Build(ImplicitSplitConfig config, params string[] courses)
    {
        LessonSpec[] lessons = [.. courses.Select(course => new LessonSpec(course))];
        return BuildLabeled(config, lessons);
    }

    private static Schedule BuildLabeled(ImplicitSplitConfig config, LessonSpec[] lessons)
    {
        var builder = CreateBuilder(config);
        AddLessons(builder, lessons);
        return builder.Build();
    }

    private static void AddLessons(ScheduleBuilder builder, IEnumerable<LessonSpec> lessons)
    {
        foreach (var spec in lessons)
        {
            var lesson = builder.RegularLesson();
            lesson.Course(builder.Course(spec.CourseName));
            lesson.Group(builder.Group(Group));
            lesson.DayOfWeek(DayOfWeek.Monday);
            lesson.TimeSlot(new(0));
            lesson.Specialization(new(spec.Specialization));
            lesson.Alternative(new(spec.Alternative));
        }
    }

    private static ImmutableArray<OpenChoice> OpenChoicesOf(Schedule schedule)
    {
        return OpenChoices.Build(schedule)
            .Of(GroupOf(schedule));
    }

    private static GroupId GroupOf(Schedule schedule)
    {
        return schedule.EnumerateGroups()
            .Single().Id;
    }

    private static string[] AttendedBy(Schedule schedule, GroupFilter filter)
    {
        return
        [
            .. schedule.Filter(new()
                {
                    GroupFilter = filter,
                })
                .EnumerateLessons()
                .Select(x => schedule.Get(x.Lesson.Course).FullName)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string[] Attended(Schedule schedule, params string[] selected)
    {
        var filter = new GroupFilter
        {
            OneOfGroupIds = [GroupOf(schedule)],
            Alternatives = [.. selected.Select(value => new Alternative(value))],
        };
        return AttendedBy(schedule, filter);
    }

    private static Schedule BuildTwoOpenBlocs()
    {
        return Build(
            TwoBlocs,
            Mobile,
            Audio,
            Networks,
            VirtualReality,
            "Shared");
    }

    [Fact]
    public void EachBlocIsChosenIndependently()
    {
        var schedule = BuildTwoOpenBlocs();

        var open = OpenChoicesOf(schedule);

        Assert.Equal(expected: ["Bloc 1", "Bloc 2"], actual: open.Select(choice => choice.Name));
        Assert.Equal(expected: [Mobile, Networks, "Shared"], actual: Attended(schedule, Mobile, Networks));
    }

    [Fact]
    public void BlocWithoutASelectionIsNotRestricted()
    {
        var schedule = BuildTwoOpenBlocs();

        var attended = Attended(schedule, Mobile);

        Assert.Equal(expected: 4, actual: attended.Length);
        Assert.DoesNotContain(expected: Audio, collection: attended);
    }

    [Fact]
    public void CombinationsPickOneOptionOfEveryOpenBloc()
    {
        var schedule = BuildTwoOpenBlocs();

        var info = schedule.GetGroupPartitionInfo()
            .Single().Value;

        Assert.Equal(
            expected:
            [
                $"{Audio} + {VirtualReality}",
                $"{Audio} + {Networks}",
                $"{Mobile} + {VirtualReality}",
                $"{Mobile} + {Networks}",
            ],
            actual: info.Combinations.Select(combination => combination.Choices.ToString()));
        Assert.All(info.Combinations, AttendsThreeLessons);
        return;

        void AttendsThreeLessons(GroupCombination combination)
        {
            var filter = combination.ToGroupFilter(GroupOf(schedule));
            Assert.Equal(expected: 3, actual: AttendedBy(schedule, filter).Length);
        }
    }

    [Fact]
    public void OnlyObservedOptionIsSharedByTheGroup()
    {
        var schedule = Build(
            TwoBlocs,
            Mobile,
            "Shared");

        var open = OpenChoicesOf(schedule);
        Assert.Empty(open);
        Assert.Equal(expected: [Mobile, "Shared"], actual: Attended(schedule, Audio));
    }

    [Fact]
    public void OptionalBlocIsOpenWithASingleOptionAndCanBeDeclined()
    {
        var config = ThirdYear(scope => scope.ChoiceBloc("Module", bloc =>
        {
            bloc.Option("Pedagogy", "Pedagogy");
            bloc.CanDecline("No pedagogy");
        }));
        var schedule = Build(
            config,
            "Pedagogy",
            "Shared");

        var open = OpenChoicesOf(schedule)
            .Single();

        Assert.Equal(expected: ["Pedagogy", "No pedagogy"], actual: open.Options.Select(option => option.Value));
        Assert.Equal(expected: ["Pedagogy", "Shared"], actual: Attended(schedule, "Pedagogy"));
        Assert.Equal(expected: ["Shared"], actual: Attended(schedule, "No pedagogy"));
    }

    [Fact]
    public void LessonAlternativeNamesItsOptionAheadOfTheCourse()
    {
        var config = ThirdYear(scope => scope.ChoiceBloc("Humanities", bloc =>
        {
            bloc.Option("Section 1");
            bloc.Option("Section 2");
            bloc.Option("Psychology", "Psychology");
        }));
        var schedule = BuildLabeled(
            config,
            [
                new(CourseName: "Entrepreneurship", Alternative: "Section 1"),
                new(CourseName: "Entrepreneurship", Alternative: "Section 2"),
                new("Psychology"),
            ]);

        Assert.Equal(expected: ["Entrepreneurship"], actual: Attended(schedule, "Section 2"));
        Assert.Equal(expected: ["Psychology"], actual: Attended(schedule, "Psychology"));
    }

    [Fact]
    public void DeclaredOptionReplacesTheRegistryLabelOfItsLessons()
    {
        var schedule = BuildLabeled(
            TwoBlocs,
            [
                new(CourseName: Mobile, Specialization: "Dev"),
                new(CourseName: Audio, Specialization: "Games"),
                new(CourseName: Networks, Specialization: "Dev"),
                new(CourseName: VirtualReality, Specialization: "Games"),
            ]);
        var developers = new GroupFilter
        {
            OneOfGroupIds = [GroupOf(schedule)],
            Specializations = [new("Dev")],
        };

        var info = schedule.GetGroupPartitionInfo()
            .Single().Value;

        Assert.All(info.Combinations, combination => Assert.Null(combination.Specialization));
        Assert.Contains(
            schedule.EnumerateAllLessons(),
            accessor => accessor.Lesson.Specialization == new Specialization("Dev"));
        Assert.Equal(expected: 4, actual: AttendedBy(schedule, developers).Length);
    }

    [Theory]
    [InlineData(Mobile, Audio, false)]
    [InlineData(Mobile, Networks, true)]
    public void OnlyOptionsOfOneBlocMayShareASlot(
        string first,
        string second,
        bool overlaps)
    {
        var builder = CreateBuilder(TwoBlocs);
        builder.OverlapValidationConfig = new();
        AddLessons(
            builder,
            [
                new(CourseName: first, Specialization: "Dev"),
                new(CourseName: second, Specialization: "Games"),
            ]);

        var error = Record.Exception(() => builder.Build());

        if (overlaps)
        {
            Assert.IsType<OverlappingLessonsException>(error);
        }
        else
        {
            Assert.Null(error);
        }
    }

    [Theory]
    [InlineData("bloc", "Bloc 1", "Other", "Other")]
    [InlineData("option", "Bloc 3", Mobile, "Other")]
    [InlineData("course", "Bloc 3", "Other", Mobile)]
    public void RepeatedDeclarationIsAmbiguous(
        string kind,
        string bloc,
        string option,
        string course)
    {
        var config = ThirdYear(scope =>
        {
            scope.ChoiceBloc("Bloc 1", x => x.Option(Mobile, Mobile));
            scope.ChoiceBloc(bloc, x => x.Option(option, course));
        });

        var error = Assert.Throws<AmbiguousChoiceBlocException>(() => Build(config, Mobile));

        Assert.Equal(expected: kind, actual: error.Kind);
        Assert.Equal(expected: Group, actual: error.GroupName);
    }

    [Fact]
    public void OneCourseUnderTwoNamesCannotBeInTwoOptions()
    {
        var config = ThirdYear(scope =>
        {
            scope.ChoiceBloc("Bloc 1", x => x.Option(Mobile, Mobile));
            scope.ChoiceBloc("Bloc 2", x => x.Option("Other", MobileAlias));
        });

        var error = Assert.Throws<AmbiguousChoiceBlocException>(() => BuildAliased(config));

        Assert.Equal(expected: "course", actual: error.Kind);
        Assert.Equal(expected: Mobile, actual: error.Value);
    }

    [Fact]
    public void AnOptionCanGiveAllNamesOfItsCourse()
    {
        var config = ThirdYear(scope => scope.ChoiceBloc(
            "Bloc 1",
            x => x.Option(
                Mobile,
                Mobile,
                MobileAlias)));

        var schedule = BuildAliased(config);

        var bloc = Assert.Single(schedule.Get(GroupOf(schedule)).ChoiceBlocs);
        Assert.Single(Assert.Single(bloc.Options).Courses);
    }

    [Fact]
    public void EachStudentSelectionHasItsOwnFileName()
    {
        var names = PartitionInfoOf(BuildTwoOpenBlocs())
            .NameCombinations(Group)
            .Select(x => x.FileName);

        Assert.Equal(
            [
                $"{Group}_{Audio}-{VirtualReality}",
                $"{Group}_{Audio}-{Networks}",
                $"{Group}_{Mobile}-{VirtualReality}",
                $"{Group}_{Mobile}-{Networks}",
            ],
            names);
    }

    [Fact]
    public void StudentSelectionsCannotShareAFileName()
    {
        var config = ThirdYear(scope => scope.ChoiceBloc("Bloc 1", bloc =>
        {
            bloc.Option("UI/UX", Mobile);
            bloc.Option("UI-UX", Audio);
        }));
        var info = PartitionInfoOf(Build(config, Mobile, Audio));

        var error = Assert.Throws<DuplicateCombinationFileNameException>(() => info.NameCombinations(Group));

        Assert.Equal($"{Group}_UI-UX", error.FileName);
    }

    private static GroupPartitionInfo PartitionInfoOf(Schedule schedule)
    {
        return schedule.GetGroupPartitionInfo(registry: null)[GroupOf(schedule)];
    }

    private static Schedule BuildAliased(ImplicitSplitConfig config)
    {
        var builder = CreateBuilder(config);
        _ = builder.Course(Mobile, MobileAlias);
        AddLessons(builder, [new(Mobile)]);
        return builder.Build();
    }

    [Fact]
    public async Task SerializationRoundTripsTheBlocs()
    {
        var schedule = BuildTwoOpenBlocs();
        using var stream = new MemoryStream();
        await ScheduleSerializer.Serialize()
            .Input(schedule)
            .Output(stream)
            .Hash("hash")
            .ExecuteAsync(CancellationToken.None);
        stream.Position = 0;

        var model = await ScheduleSerializer.Deserialize(stream, CancellationToken.None);
        var builder = CreateBuilder(config: null);
        ScheduleSerializer.AddToBuilder(builder, model);
        var restored = builder.Build();

        Assert.Equal(
            expected: Attended(schedule, Audio, VirtualReality),
            actual: Attended(restored, Audio, VirtualReality));
        Assert.Equal(expected: ["Bloc 1", "Bloc 2"], actual: OpenChoicesOf(restored).Select(choice => choice.Name));
    }

    [Fact]
    public void ThirdYearOfThePlanHasThreeIndependentPackages()
    {
        var schedule = Build(
            ScheduleDefaults.Config.ImplicitSplitConfig,
            "Securitatea aplicațiilor enterprise",
            Audio,
            "Securitatea aplicațiilor web și mobile",
            Networks,
            "Server-side",
            "Fotogrametrie și scanare 3D",
            "Shared");
        var attended = Attended(
            schedule,
            Audio,
            Networks,
            "Dezvoltarea de aplicații server-side");

        var open = OpenChoicesOf(schedule);

        Assert.Equal(expected: 3, actual: open.Length);
        Assert.Equal(expected: [Audio, Networks, "Server-side", "Shared"], actual: attended);
    }
}
