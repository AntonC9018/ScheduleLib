using System.Collections.Immutable;
using ScheduleLib.Builders;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.GroupParser;

namespace ScheduleLib.OnlineRegistry.Tests;

public sealed class RegistryRosterFallbackTests
{
    private sealed class FallbackFixture
    {
        public Schedule Schedule { get; }
        public CourseId Course { get; }
        public GroupId Dj2502 { get; }
        public GroupId Dj2503 { get; }
        public GroupId Dj2504 { get; }
        public AnyLessonId Dj2503Lab1 { get; }
        public AnyLessonId Dj2503Lab2 { get; }
        public AnyLessonId Dj2502LabSub1 { get; }
        public AnyLessonId Dj2503LabSub1 { get; }
        public AnyLessonId Dj2502Curs { get; }
        public AnyLessonId Dj2503Curs { get; }

        public FallbackFixture()
        {
            var builder = new ScheduleBuilder();
            builder.GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            });
            Course = builder.Course("Progr. C++");
            Dj2502 = builder.Group("DJ2502(ru)");
            Dj2503 = builder.Group("DJ2503(en)");
            Dj2504 = builder.Group("DJ2504(ro)");
            var teacher = builder.Teacher("Curmanschii Anton");

            var lab1 = builder.RegularLesson(lesson =>
            {
                lesson.Course(Course);
                lesson.Group(Dj2503);
                lesson.Type(LessonType.Lab);
                lesson.DayOfWeek(DayOfWeek.Tuesday);
                lesson.Parity(Parity.OddWeek);
                lesson.TimeSlot(new TimeSlot(1));
                lesson.Teacher(teacher);
            });
            Dj2503Lab1 = new AnyLessonId(LessonRegularity.Weekly, lab1.Id);
            var lab2 = builder.RegularLesson(lesson =>
            {
                lesson.Course(Course);
                lesson.Group(Dj2503);
                lesson.Type(LessonType.Lab);
                lesson.DayOfWeek(DayOfWeek.Tuesday);
                lesson.TimeSlot(new TimeSlot(2));
                lesson.Teacher(teacher);
            });
            Dj2503Lab2 = new AnyLessonId(LessonRegularity.Weekly, lab2.Id);
            var sub1 = builder.RegularLesson(lesson =>
            {
                lesson.Course(Course);
                lesson.Group(Dj2502);
                lesson.SubGroup(new SubGroup("I"));
                lesson.Type(LessonType.Lab);
                lesson.DayOfWeek(DayOfWeek.Monday);
                lesson.TimeSlot(TimeSlot.First);
                lesson.Teacher(teacher);
            });
            Dj2502LabSub1 = new AnyLessonId(LessonRegularity.Weekly, sub1.Id);
            var dj2503Sub1 = builder.RegularLesson(lesson =>
            {
                lesson.Course(Course);
                lesson.Group(Dj2503);
                lesson.SubGroup(new SubGroup("I"));
                lesson.Type(LessonType.Lab);
                lesson.DayOfWeek(DayOfWeek.Wednesday);
                lesson.TimeSlot(TimeSlot.First);
                lesson.Teacher(teacher);
            });
            Dj2503LabSub1 = new AnyLessonId(LessonRegularity.Weekly, dj2503Sub1.Id);
            var curs2 = builder.RegularLesson(lesson =>
            {
                lesson.Course(Course);
                lesson.Group(Dj2502);
                lesson.Type(LessonType.Curs);
                lesson.DayOfWeek(DayOfWeek.Thursday);
                lesson.TimeSlot(new TimeSlot(3));
                lesson.Teacher(teacher);
            });
            Dj2502Curs = new AnyLessonId(LessonRegularity.Weekly, curs2.Id);
            var curs3 = builder.RegularLesson(lesson =>
            {
                lesson.Course(Course);
                lesson.Group(Dj2503);
                lesson.Type(LessonType.Curs);
                lesson.DayOfWeek(DayOfWeek.Thursday);
                lesson.TimeSlot(new TimeSlot(3));
                lesson.Teacher(teacher);
            });
            Dj2503Curs = new AnyLessonId(LessonRegularity.Weekly, curs3.Id);
            Schedule = builder.Build();
        }
    }

    private static BuiltRegistryConfig DefaultConfig()
    {
        return new BuiltRegistryConfig
        {
            Credentials = null!,
            ExtraLessonInstanceAction = ExtraLessonInstanceAction.LeaveAlone,
            EquationCommandsDerivation = null!,
            CommandProcessingConfig = default,
        };
    }

    private static GroupLink SingleGroupLink(
        GroupId group,
        string uri,
        SubGroup? subGroup = null,
        bool isAdditionalCourses = false)
    {
        var foundGroups = new FoundGroups
        {
            Value = [group],
            IsWildcard = false,
        };
        var partition = new GroupPartitionKey(subGroup ?? SubGroup.All, Specialization.All);
        var listUri = new Uri(uri);
        var evaluationUri = new Uri($"{uri}/eval");
        return new GroupLink(
            foundGroups,
            partition,
            uri: listUri,
            evaluationUri: evaluationUri,
            isAdditionalCourses: isAdditionalCourses);
    }

    private static HtmlStudent ActiveStudent(string name) => new(name, IsExpelled: false);

    private static HtmlStudent ExpelledStudent(string name) => new(name, IsExpelled: true);

    private static StudentAttendanceList BuildAttendance(
        CourseId course,
        GroupId group,
        LessonType lessonType,
        string[] studentNames,
        GroupPartitionKey? partition = null,
        bool emptyBoundColumns = false)
    {
        var parsedNames = studentNames.Select(StudentNameParser.Parse)
            .ToImmutableArray();
        var names = NamesInDb.Create(parsedNames);
        var marks = Enumerable.Repeat(Attendance.NotPresent, parsedNames.Length)
            .ToImmutableArray();
        var lists = new AttendanceLists([new DayAttendanceList(marks)]);
        var bound = emptyBoundColumns
            ? ImmutableDictionary<DateTime, int>.Empty
            : null;
        var key = new StudentsLookupKey(
            courseId: course,
            groups: [group],
            groupPartition: partition ?? GroupPartitionKey.All,
            lessonType: lessonType);
        return new StudentAttendanceList(new Dictionary<StudentsLookupKey, StudentAttendanceList.BetterAttendances>
        {
            [key] = new(lists, names, BoundColumnsByOccurrence: bound),
        });
    }

    [Fact]
    public async Task UncoveredEnglishLabStudentsResolveToDisjointWholeGroupHostWithAllKeyLessons()
    {
        var f = new FallbackFixture();
        var hostLink = SingleGroupLink(f.Dj2502, "https://registry.test/dj2502");
        var primaryLink = SingleGroupLink(f.Dj2503, "https://registry.test/dj2501-en");
        var destinations = new RegistryLessonDestination[]
        {
            new(hostLink, new([f.Dj2502Curs], GroupPartitionKey.All)),
            new(primaryLink, new([f.Dj2503Lab1, f.Dj2503Lab2], GroupPartitionKey.All)),
        };
        var routed = new Dictionary<Uri, Dictionary<AnyLessonId, LessonGroups>>
        {
            [hostLink.Uri] = new()
            {
                [f.Dj2502Curs] = [f.Dj2502],
            },
            [primaryLink.Uri] = new()
            {
                [f.Dj2503Lab1] = [f.Dj2503],
                [f.Dj2503Lab2] = [f.Dj2503],
            },
        };
        var attendance = BuildAttendance(
            f.Course,
            f.Dj2503,
            LessonType.Lab,
            ["Alpha One", "Straggler One", "Straggler Two"]);

        var fallback = RegistryRosterFallback.Create(
            f.Schedule,
            DefaultConfig(),
            f.Course,
            destinations,
            routed,
            attendance);

        var rosters = new Dictionary<Uri, HtmlStudent[]>
        {
            [primaryLink.Uri] = [ActiveStudent("Alpha One"), ExpelledStudent("Straggler Two")],
            [hostLink.Uri] =
            [
                ActiveStudent("Russian Student"),
                ActiveStudent("Straggler One"),
                ActiveStudent("Straggler Two"),
            ],
        };

        var diagnostics = new RegistrySyncDiagnostics();
        var assignments = await fallback.ResolveForHostAsync(
            hostLink,
            rosters[hostLink.Uri],
            uri => Task.FromResult<HtmlStudent[]?>(rosters[uri]),
            new HashSet<Uri>(),
            diagnostics);

        var assignment = Assert.Single(assignments);
        Assert.Equal(expected: 2, actual: assignment.Lessons.Count);
        Assert.Contains(f.Dj2503Lab1, assignment.Lessons);
        Assert.Contains(f.Dj2503Lab2, assignment.Lessons);
        Assert.Equal(expected: 2, actual: assignment.AllowedSourceNames.Count);
        var stragglerName = StudentNameParser.Parse("Straggler One");
        Assert.Contains(stragglerName, assignment.AllowedSourceNames);
        Assert.Contains(StudentNameParser.Parse("Straggler Two"), assignment.AllowedSourceNames);
        Assert.Empty(diagnostics.Items);
    }

    [Fact]
    public async Task ExpelledStudentOnHostAndEmptyBoundColumnsDoNotTriggerFallback()
    {
        var f = new FallbackFixture();
        var hostLink = SingleGroupLink(f.Dj2502, "https://registry.test/dj2502");
        var primaryLink = SingleGroupLink(f.Dj2503, "https://registry.test/dj2501-en");
        var destinations = new RegistryLessonDestination[]
        {
            new(hostLink, new([f.Dj2502Curs], GroupPartitionKey.All)),
            new(primaryLink, new([f.Dj2503Lab1], GroupPartitionKey.All)),
        };
        var routed = new Dictionary<Uri, Dictionary<AnyLessonId, LessonGroups>>
        {
            [hostLink.Uri] = new()
            {
                [f.Dj2502Curs] = [f.Dj2502],
            },
            [primaryLink.Uri] = new()
            {
                [f.Dj2503Lab1] = [f.Dj2503],
            },
        };

        var emptyBoundAttendance = BuildAttendance(
            f.Course,
            f.Dj2503,
            LessonType.Lab,
            ["Straggler One"],
            emptyBoundColumns: true);
        var fallbackEmpty = RegistryRosterFallback.Create(
            f.Schedule,
            DefaultConfig(),
            f.Course,
            destinations,
            routed,
            emptyBoundAttendance);
        Assert.False(fallbackEmpty.HasCandidates);

        var attendance = BuildAttendance(
            f.Course,
            f.Dj2503,
            LessonType.Lab,
            ["Straggler One"]);
        var fallback = RegistryRosterFallback.Create(
            f.Schedule,
            DefaultConfig(),
            f.Course,
            destinations,
            routed,
            attendance);
        var assignments = await fallback.ResolveForHostAsync(
            hostLink,
            [ExpelledStudent("Straggler One")],
            _ => Task.FromResult<HtmlStudent[]?>([ActiveStudent("Alpha One")]),
            new HashSet<Uri>(),
            diagnostics: null);
        Assert.Empty(assignments);
    }

    [Fact]
    public async Task SkipsWithDiagnosticOnOwnGroupSubgroupEnrollmentAmbiguousHostAndAmbiguousName()
    {
        var f = new FallbackFixture();
        var hostA = SingleGroupLink(f.Dj2502, "https://registry.test/dj2502");
        var hostB = SingleGroupLink(f.Dj2504, "https://registry.test/dj2504");
        var subGroupI = new SubGroup("I");
        var subGroupII = new SubGroup("II");
        var partitionI = new GroupPartitionKey(subGroupI, Specialization.All);
        var partitionII = new GroupPartitionKey(subGroupII, Specialization.All);
        var primarySub1 = SingleGroupLink(f.Dj2503, "https://registry.test/dj2503-s1", subGroupI);
        var siblingSub2 = SingleGroupLink(f.Dj2503, "https://registry.test/dj2503-s2", subGroupII);
        var destinations = new RegistryLessonDestination[]
        {
            new(hostA, new([f.Dj2502Curs], GroupPartitionKey.All)),
            new(hostB, new([], GroupPartitionKey.All)),
            new(primarySub1, new([f.Dj2503LabSub1], partitionI)),
            new(siblingSub2, new([], partitionII)),
        };
        var routed = new Dictionary<Uri, Dictionary<AnyLessonId, LessonGroups>>
        {
            [hostA.Uri] = new()
            {
                [f.Dj2502Curs] = [f.Dj2502],
            },
            [hostB.Uri] = new(),
            [primarySub1.Uri] = new()
            {
                [f.Dj2503LabSub1] = [f.Dj2503],
            },
            [siblingSub2.Uri] = new(),
        };
        var attendance = BuildAttendance(
            f.Course,
            f.Dj2503,
            LessonType.Lab,
            ["Subgroup Straggler", "Dual Host", "Duplicate Name"],
            partition: partitionI);

        var fallback = RegistryRosterFallback.Create(
            f.Schedule,
            DefaultConfig(),
            f.Course,
            destinations,
            routed,
            attendance);

        var rosters = new Dictionary<Uri, HtmlStudent[]>
        {
            [primarySub1.Uri] = [ActiveStudent("Other Student")],
            [siblingSub2.Uri] = [ActiveStudent("Subgroup Straggler")],
            [hostA.Uri] =
            [
                ActiveStudent("Subgroup Straggler"),
                ActiveStudent("Dual Host"),
                ActiveStudent("Duplicate Name Ion"),
                ActiveStudent("Duplicate Name Petru"),
            ],
            [hostB.Uri] = [ActiveStudent("Dual Host")],
        };

        var diagnostics = new RegistrySyncDiagnostics();
        var assignments = await fallback.ResolveForHostAsync(
            hostA,
            rosters[hostA.Uri],
            uri => Task.FromResult<HtmlStudent[]?>(rosters[uri]),
            new HashSet<Uri>(),
            diagnostics);

        Assert.Empty(assignments);
        Assert.Equal(expected: 3, actual: diagnostics.Items.Count);
        Assert.All(
            diagnostics.Items,
            item => Assert.Equal(
                expected: RegistrySyncDiagnosticKind.RegistryRosterFallbackSkipped,
                actual: item.Kind));
        Assert.Contains(
            diagnostics.Items,
            item => item.Detail.Contains("Subgroup Straggler", StringComparison.Ordinal));
        Assert.Contains(
            diagnostics.Items,
            item => item.Detail.Contains("Dual Host", StringComparison.Ordinal));
        Assert.Contains(
            diagnostics.Items,
            item => item.Detail.Contains("Duplicate Name", StringComparison.Ordinal));
    }

    [Fact]
    public void HostEligibilityExcludesWildcardCombinedSubgroupAndAdditionalCourses()
    {
        var f = new FallbackFixture();
        var single = SingleGroupLink(f.Dj2502, "https://registry.test/single");
        var subgroup = SingleGroupLink(f.Dj2502, "https://registry.test/sub", new SubGroup("I"));
        var se = SingleGroupLink(f.Dj2502, "https://registry.test/se", isAdditionalCourses: true);
        var wildUri = new Uri("https://registry.test/wild");
        var wildEvalUri = new Uri("https://registry.test/wild/eval");
        var wildcard = new GroupLink(
            new FoundGroups
            {
                Value = [f.Dj2502],
                IsWildcard = true,
            },
            GroupPartitionKey.All,
            uri: wildUri,
            evaluationUri: wildEvalUri);
        var combUri = new Uri("https://registry.test/comb");
        var combEvalUri = new Uri("https://registry.test/comb/eval");
        var combined = new GroupLink(
            new FoundGroups
            {
                Value = [f.Dj2502, f.Dj2503],
                IsWildcard = false,
                IsCombined = true,
            },
            GroupPartitionKey.All,
            uri: combUri,
            evaluationUri: combEvalUri);

        Assert.True(RegistryRosterFallback.IsEligibleHost(single));
        Assert.False(RegistryRosterFallback.IsEligibleHost(subgroup));
        Assert.False(RegistryRosterFallback.IsEligibleHost(se));
        Assert.False(RegistryRosterFallback.IsEligibleHost(wildcard));
        Assert.False(RegistryRosterFallback.IsEligibleHost(combined));
    }

    [Fact]
    public void CursLessonsAreExcludedFromRosterFallback()
    {
        var f = new FallbackFixture();
        var hostLink = SingleGroupLink(f.Dj2502, "https://registry.test/dj2502");
        var primaryLink = SingleGroupLink(f.Dj2503, "https://registry.test/dj2501-en");
        var destinations = new RegistryLessonDestination[]
        {
            new(hostLink, new([f.Dj2502Curs], GroupPartitionKey.All)),
            new(primaryLink, new([f.Dj2503Curs], GroupPartitionKey.All)),
        };
        var routed = new Dictionary<Uri, Dictionary<AnyLessonId, LessonGroups>>
        {
            [hostLink.Uri] = new()
            {
                [f.Dj2502Curs] = [f.Dj2502],
            },
            [primaryLink.Uri] = new()
            {
                [f.Dj2503Curs] = [f.Dj2503],
            },
        };
        var attendance = BuildAttendance(
            f.Course,
            f.Dj2503,
            LessonType.Curs,
            ["Straggler One"]);

        var fallback = RegistryRosterFallback.Create(
            f.Schedule,
            DefaultConfig(),
            f.Course,
            destinations,
            routed,
            attendance);

        Assert.False(fallback.HasCandidates);
    }

    [Fact]
    public async Task LessonsWithDifferentPrimaryRoutesDoNotPoolPrimaryCoverage()
    {
        var f = new FallbackFixture();
        var hostLink = SingleGroupLink(f.Dj2502, "https://registry.test/dj2502");
        var combinedLink = SingleGroupLink(f.Dj2503, "https://registry.test/dj2503-combined");
        var ordinaryLink = SingleGroupLink(f.Dj2503, "https://registry.test/dj2503-ordinary");
        var destinations = new RegistryLessonDestination[]
        {
            new(hostLink, new([], GroupPartitionKey.All)),
            new(combinedLink, new([f.Dj2503Lab1], GroupPartitionKey.All)),
            new(ordinaryLink, new([f.Dj2503Lab2], GroupPartitionKey.All)),
        };
        var routed = new Dictionary<Uri, Dictionary<AnyLessonId, LessonGroups>>
        {
            [hostLink.Uri] = [],
            [combinedLink.Uri] = new()
            {
                [f.Dj2503Lab1] = [f.Dj2503],
            },
            [ordinaryLink.Uri] = new()
            {
                [f.Dj2503Lab2] = [f.Dj2503],
            },
        };
        var attendance = BuildAttendance(
            f.Course,
            f.Dj2503,
            LessonType.Lab,
            ["Alpha One", "Straggler One"]);

        var fallback = RegistryRosterFallback.Create(
            f.Schedule,
            DefaultConfig(),
            f.Course,
            destinations,
            routed,
            attendance);

        var rosters = new Dictionary<Uri, HtmlStudent[]>
        {
            [combinedLink.Uri] = [ActiveStudent("Alpha One"), ActiveStudent("Straggler One")],
            [ordinaryLink.Uri] = [ActiveStudent("Alpha One")],
            [hostLink.Uri] = [ActiveStudent("Beta One"), ActiveStudent("Straggler One")],
        };

        var assignments = await fallback.ResolveForHostAsync(
            hostLink,
            rosters[hostLink.Uri],
            uri => Task.FromResult<HtmlStudent[]?>(rosters[uri]),
            new HashSet<Uri>(),
            diagnostics: null);

        var assignment = Assert.Single(assignments);
        var onlyLesson = Assert.Single(assignment.Lessons);
        Assert.Equal(expected: f.Dj2503Lab2, actual: onlyLesson);
        var stragglerName = StudentNameParser.Parse("Straggler One");
        Assert.Contains(stragglerName, assignment.AllowedSourceNames);
    }

    [Fact]
    public void ForeignScopeDetectionHandlesMergedAndRetiredCanonicalScopes()
    {
        var foreignKnownScopes = new[] { "DJ2503 (en)", "DJ2504 (en)" };
        var ownKnownScopes = new[] { "DJ2502 (ru)", "DJ2502 (ru), DJ2503 (en) /ru" };
        var ownGroupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "DJ2502" };

        Assert.True(RegistryTopicScope.IsForeignScopedTopic(
            topic: "Lab 1 (DJ2503 (en), DJ2504 (en))",
            foreignKnownScopes: foreignKnownScopes,
            ownKnownScopes: ownKnownScopes,
            ownGroupNames: ownGroupNames));
        bool retiredForeign = RegistryTopicScope.IsForeignScopedTopic(
            topic: "Lab 1 (DJ2599 (en))",
            foreignKnownScopes: [],
            ownKnownScopes: ownKnownScopes,
            ownGroupNames: ownGroupNames);
        Assert.True(retiredForeign);
        Assert.True(RegistryTopicScope.IsForeignScopedTopic(
            topic: "(DJ2503 (en))",
            foreignKnownScopes: foreignKnownScopes,
            ownKnownScopes: ownKnownScopes,
            ownGroupNames: ownGroupNames));
        Assert.False(RegistryTopicScope.IsForeignScopedTopic(
            topic: "Lecture 1 (DJ2502 (ru), DJ2503 (en) /ru)",
            foreignKnownScopes: foreignKnownScopes,
            ownKnownScopes: ownKnownScopes,
            ownGroupNames: ownGroupNames));
        Assert.False(RegistryTopicScope.IsForeignScopedTopic(
            topic: "Feature (optional)",
            foreignKnownScopes: foreignKnownScopes,
            ownKnownScopes: ownKnownScopes,
            ownGroupNames: ownGroupNames));
    }

    [Fact]
    public void StudentCoverageReportIgnoresExpelledDuplicateOfFallbackStudent()
    {
        var f = new FallbackFixture();
        var attendance = BuildAttendance(
            f.Course,
            f.Dj2502,
            LessonType.Curs,
            ["Beta One"]);
        var coverage = new RegistryStudentCoverage(attendance, aliases: null);
        var cursKey = new StudentsLookupKey(
            courseId: f.Course,
            groups: [f.Dj2502],
            groupPartition: GroupPartitionKey.All,
            lessonType: LessonType.Curs);
        var hostRoster = new[]
        {
            ActiveStudent("Beta One"),
            ActiveStudent("Straggler One"),
            ExpelledStudent("Straggler One"),
        };
        var extraMatched = new[] { StudentNameParser.Parse("Straggler One") };

        coverage.Observe(
            students: hostRoster,
            routedKeys: [cursKey],
            membershipKeys: [cursKey],
            extraMatchedNames: extraMatched);

        var diagnostics = new RegistrySyncDiagnostics();
        coverage.Report(f.Schedule, f.Course, diagnostics);

        Assert.Empty(diagnostics.Items);
    }
}
