using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Anton.LayeredData;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;
using ScheduleLib.Builders;
using ScheduleLib.Cli;
using ScheduleLib.Dates;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.GroupParser;
using Tests.ScheduleCommon;

public sealed class RegistryLabDestinationTests
{
    [Theory]
    [InlineData(
        false,
        false,
        false)]
    [InlineData(
        false,
        false,
        true)]
    [InlineData(
        false,
        true,
        false)]
    [InlineData(
        false,
        true,
        true)]
    [InlineData(
        true,
        false,
        false)]
    [InlineData(
        true,
        false,
        true)]
    [InlineData(
        true,
        true,
        false)]
    [InlineData(
        true,
        true,
        true)]
    public async Task IntakeFallbackPlansScopedLabsForEachScheduledParent(
        bool combined,
        bool ownLecture,
        bool explicitApply)
    {
        await using var fixture = await Fixture.Create(ownLecture: ownLecture, ownLabs: true);
        var navigator = fixture.Navigator(wildcard: true, combined: combined);
        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            explicitApply);

        Assert.NotEmpty(plan);
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnsafeRegistryLabCleanup);
        Assert.Contains(plan, action => action.Topic == "lab (IA2403 (ru) /spec:DezvoltareaAplicatiilor)");
        Assert.Contains(plan, action => action.Topic == "lab (IA2404 (ru) /spec:DezvoltareaAplicatiilor)");
        if (ownLecture)
        {
            Assert.Contains(
                "lecture (IA2403 (ru), IA2404 (ru) /spec:DezvoltareaAplicatiilor)",
                plan.Select(action => action.Topic));
        }

        Assert.True(navigator.Reads > 0);
    }

    [Fact]
    public async Task CliPreviewsScopedFallbackLabsWithoutSubmissions()
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(wildcard: true, combined: false);
        var diagnostics = new RegistrySyncDiagnostics();
        using var output = new StringWriter();
        var original = Console.Out;
        Console.SetOut(output);
        try
        {
            await using var provider = new Provider(
                fixture,
                navigator,
                diagnostics);
            var command = new Commands(provider);
            Assert.Equal(
                expected: 0,
                actual: await command.Sync(
                    new(),
                    new()
                    {
                        Profile = "teacher",
                    },
                    new()
                    {
                        Json = true,
                    },
                    new()
                    {
                        Apply = false,
                    }));
            using var result = System.Text.Json.JsonDocument.Parse(output.ToString());
            Assert.Equal(
                expected: "preview",
                actual: result.RootElement.GetProperty("status")
                    .GetString());
            Assert.Equal(
                expected: 0,
                actual: result.RootElement.GetProperty("errors")
                    .GetArrayLength());
            Assert.True(result.RootElement.GetProperty("data")
                    .GetProperty("outcomes")
                    .GetArrayLength()
                > 0);
            Assert.True(navigator.Reads > 0);
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SpecificParentTakesItsLabsWhileOtherParentUsesFallback(bool explicitApply)
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true);
        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            explicitApply);

        Assert.NotEmpty(plan);
        Assert.Contains(
            plan,
            action =>
            {
                if (action.Destination != "https://registry.test/explicit-group")
                {
                    return false;
                }

                if (action.Topic == "lab")
                {
                    return true;
                }

                return false;
            });
        var fallback = plan.Where(action => action.Destination == navigator.Group.Uri.ToString())
            .ToArray();
        Assert.NotEmpty(fallback);
        Assert.All(
            fallback,
            action => Assert.Equal(expected: "lab (IA2404 (ru) /spec:DezvoltareaAplicatiilor)", actual: action.Topic));
        Assert.All(fallback, action => Assert.Equal(expected: DayOfWeek.Friday, actual: action.Date.DayOfWeek));
        Assert.Contains(navigator.Group.Uri, navigator.ReadUris);

        Assert.Contains(new Uri("https://registry.test/explicit-group"), navigator.ReadUris);
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnsafeRegistryLabCleanup);
    }

    private sealed class Commands(Provider provider) : RegistryCommands
    {
        protected override IRegistryProvider CreateProvider() => provider;
        protected override IRegistryAccountLock CreateAccountLock() => new NoopLock();
    }

    private sealed class NoopLock : IRegistryAccountLock, IAsyncDisposable
    {
        public Task<IAsyncDisposable> Acquire(RegistryDestination target, CancellationToken token)
            => Task.FromResult<IAsyncDisposable>(this);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Provider(Fixture fixture, Navigator navigator, RegistrySyncDiagnostics diagnostics)
        : IRegistryProvider, IRegistrySession
    {
        public RegistryDestination Target => new(Account: "synthetic-teacher", Destination: "https://registry.test/");
        public IReadOnlyList<RegistrySyncDiagnostic> Diagnostics => diagnostics.Items;
        public RegistrySyncDiagnostics LiveDiagnostics => diagnostics;

        public Task<IRegistrySession> Open(
            SourceArguments source,
            SettingsArguments settings,
            CancellationToken token)
            => Task.FromResult<IRegistrySession>(this);

        public Task<IReadOnlyList<RegistrySyncAction>> Plan(CancellationToken token)
        {
            return fixture.Plan(
                navigator,
                diagnostics,
                explicitApply: true);
        }

        public Task PlanIntakeLabCleanup(
            Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
            CancellationToken token)
        {
            return fixture.Cleanup(
                navigator,
                diagnostics,
                onGroupPlanned,
                token);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(
        false,
        false,
        false)]
    [InlineData(
        true,
        false,
        false)]
    [InlineData(
        true,
        true,
        false)]
    [InlineData(
        true,
        false,
        true)]
    public async Task CleanupSelectsOnlyUnsafeLabColumnsAndUsesTheCliApplyBoundary(
        bool apply,
        bool failDelete,
        bool uncertainSuccessfulResponse)
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true,
            includeAllExplicitDestinations: true);
        navigator.AddMixedLessons();
        navigator.AllowDeletes = true;
        navigator.FailDelete = failDelete;
        navigator.UncertainSuccessfulResponse = uncertainSuccessfulResponse;
        var diagnostics = new RegistrySyncDiagnostics();
        await using var provider = new Provider(
            fixture,
            navigator,
            diagnostics);
        using var output = new StringWriter();
        var original = Console.Out;
        Console.SetOut(output);
        try
        {
            var exit = await new Commands(provider).CleanupIntakeLabs(
                new(),
                new()
                {
                    Profile = "teacher",
                },
                new()
                {
                    Json = true,
                },
                new()
                {
                    Apply = apply,
                });
            var expectedExitCode = failDelete ? 6 : 0;
            Assert.Equal(expected: expectedExitCode, actual: exit);
            using var result = System.Text.Json.JsonDocument.Parse(output.ToString());
            var outcomes = result.RootElement.GetProperty("data")
                .GetProperty("outcomes")
                .EnumerateArray()
                .ToArray();
            Assert.Equal(expected: 2, actual: outcomes.Length);
            Assert.All(
                outcomes,
                action => Assert.Equal(
                    expected: "delete",
                    actual: action.GetProperty("kind")
                        .GetString()));
            Assert.All(
                outcomes,
                action => Assert.Equal(
                    expected: navigator.Group.Uri.ToString(),
                    actual: action.GetProperty("destination")
                        .GetString()));
            Assert.Equal(
                expected: 1,
                actual: outcomes[0].GetProperty("attendanceCount")
                    .GetInt32());

            string ExpectedFirstOutcomeStatus()
            {
                if (!apply)
                {
                    return "planned";
                }

                if (failDelete)
                {
                    return "uncertain";
                }

                return "completed";
            }

            Assert.Equal(
                expected: ExpectedFirstOutcomeStatus(),
                actual: outcomes[0].GetProperty("status")
                    .GetString());

            string ExpectedSecondOutcomeStatus()
            {
                if (failDelete)
                {
                    return "not-attempted";
                }

                if (apply)
                {
                    return "completed";
                }

                return "planned";
            }

            Assert.Equal(
                expected: ExpectedSecondOutcomeStatus(),
                actual: outcomes[1].GetProperty("status")
                    .GetString());

            int ExpectedDeleteCalls()
            {
                if (!apply)
                {
                    return 0;
                }

                if (failDelete)
                {
                    return 1;
                }

                return 2;
            }

            Assert.Equal(expected: ExpectedDeleteCalls(), actual: navigator.DeleteCalls);
            var expectedLessonCount = apply && !failDelete ? 2 : 4;
            Assert.Equal(expected: expectedLessonCount, actual: navigator.Lessons.Count);

            Assert.DoesNotContain(new Uri("https://registry.test/explicit-group"), navigator.ReadUris);
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CleanupDoesNotReadExplicitDestinationsOrAnotherTeachersLabs(bool wildcard, bool ownLabs)
    {
        await using var fixture = await Fixture.Create(ownLecture: true, ownLabs: ownLabs);
        var navigator = fixture.Navigator(wildcard: wildcard, combined: false);
        var diagnostics = new RegistrySyncDiagnostics();
        await fixture.Cleanup(
            navigator,
            diagnostics,
            actions =>
            {
                Assert.Fail("An ineligible destination must not produce cleanup actions.");
                return Task.FromResult(true);
            },
            default);
        Assert.Equal(expected: 0, actual: navigator.Reads);
        Assert.Empty(diagnostics.Items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CleanupSkipsAConfirmedRefusalAndContinuesWithTheNextLab(bool uncertainResponse)
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true,
            includeAllExplicitDestinations: true);
        navigator.AddMixedLessons();
        navigator.AllowDeletes = true;
        navigator.RefusedLessonId = 2;
        navigator.UncertainRefusalResponse = uncertainResponse;
        await using var provider = new Provider(
            fixture,
            navigator,
            new());
        using var output = new StringWriter();
        var original = Console.Out;
        Console.SetOut(output);
        try
        {
            var exit = await new Commands(provider).CleanupIntakeLabs(
                new(),
                new()
                {
                    Profile = "teacher",
                },
                new()
                {
                    Json = true,
                },
                new()
                {
                    Apply = true,
                });
            Assert.Equal(expected: 0, actual: exit);
            using var result = System.Text.Json.JsonDocument.Parse(output.ToString());
            var actions = result.RootElement.GetProperty("data")
                .GetProperty("outcomes")
                .EnumerateArray()
                .ToArray();
            Assert.Equal(
                expected: "omitted",
                actual: actions[0].GetProperty("status")
                    .GetString());
            Assert.Contains(
                expectedSubstring: "refused",
                actualString: actions[0].GetProperty("detail")
                    .GetString());
            Assert.Equal(
                expected: "completed",
                actual: actions[1].GetProperty("status")
                    .GetString());
            Assert.Equal(expected: 2, actual: navigator.DeleteCalls);
            Assert.Equal(expected: 3, actual: navigator.Lessons.Count);
            Assert.Contains(
                result.RootElement.GetProperty("warnings")
                    .EnumerateArray(),
                warning => warning.GetString()!
                    .Contains("refused", StringComparison.Ordinal));
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task CleanupRefusesToDeleteAColumnChangedAfterPlanning()
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true,
            includeAllExplicitDestinations: true);
        navigator.AddMixedLessons();
        navigator.AllowDeletes = true;
        await fixture.Cleanup(
            navigator,
            new(),
            async actions =>
            {
                navigator.Lessons[1] = navigator.Lessons[1] with
                {
                    Mark = "am",
                };
                var error = await Assert.ThrowsAsync<RegistryActionExecutionException>(() =>
                    actions[0].Execute(default));
                Assert.False(error.SubmissionStarted);
                Assert.Equal(expected: 0, actual: navigator.DeleteCalls);
                return true;
            },
            default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExplicitParentDestinationStillPlansOnlyThatParentsLabs(bool combined)
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(wildcard: false, combined: combined);
        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            explicitApply: true);

        Assert.NotEmpty(plan);
        Assert.All(
            plan,
            action => Assert.Equal(expected: RegistrySyncActionKind.Create, actual: action.Kind));
        var expectedTopic = combined ? "lab (IA2403 (ru) /spec:DezvoltareaAplicatiilor)" : "lab";
        Assert.All(
            plan,
            action => Assert.Equal(expected: expectedTopic, actual: action.Topic));
        Assert.All(plan, action => Assert.Equal(expected: "IA2403", actual: action.Groups));
        Assert.All(plan, action => Assert.Equal(expected: DayOfWeek.Tuesday, actual: action.Date.DayOfWeek));
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnsafeRegistryLabCleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedLecturesRemainUsableWhenSeparateLabsBelongToAnotherTeacher(bool ownLecture)
    {
        await using var fixture = await Fixture.Create(ownLecture: ownLecture, ownLabs: false);
        var navigator = fixture.Navigator(wildcard: true, combined: false);
        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            explicitApply: true);

        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnsafeRegistryLabCleanup);
        if (ownLecture)
        {
            Assert.NotEmpty(plan);
            Assert.All(
                plan,
                action =>
                    Assert.Equal(
                        expected: "lecture (IA2403 (ru), IA2404 (ru) /spec:DezvoltareaAplicatiilor)",
                        actual: action.Topic));
        }
        else
        {
            Assert.Empty(plan);
            Assert.Contains(
                diagnostics.Items,
                item => item.Kind == RegistrySyncDiagnosticKind.RegistryAssignmentMismatch);
            Assert.Equal(expected: 0, actual: navigator.Reads);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CleanupPreservesAnIntakeListStillNeededForFallbackLabs(bool partiallySpecific)
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: partiallySpecific);
        navigator.AddMixedLessons();
        var diagnostics = new RegistrySyncDiagnostics();
        await fixture.Cleanup(
            navigator,
            diagnostics,
            _ => throw new InvalidOperationException("Unexpected cleanup"),
            default);
        Assert.Equal(expected: 0, actual: navigator.Reads);
        Assert.Equal(expected: 0, actual: navigator.DeleteCalls);
        Assert.Equal(expected: 4, actual: navigator.Lessons.Count);
        Assert.Contains(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.RegistryLabFallbackPreserved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FallbackUsesIndependentTopicAndAttendanceSequencesAndPreservesOtherAudienceMarks(
        bool existingOtherMark)
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(wildcard: true, combined: false);
        navigator.UseSyntheticRoster = true;
        navigator.OtherAudienceMark = existingOtherMark ? "9" : "";
        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            true,
            fixture.Attendance(),
            new IndexedTopics());
        var secondParent = plan.Where(action => action.Topic!.Contains("IA2404", StringComparison.Ordinal))
            .OrderBy(action => action.Date)
            .ToArray();
        Assert.StartsWith(expectedStartString: "Topic 1 (", actualString: secondParent[0].Topic);
        Assert.StartsWith(expectedStartString: "Topic 2 (", actualString: secondParent[1].Topic);
        await secondParent[0].Execute(default);

        var expectedFirstMark = existingOtherMark ? "9" : "";
        Assert.Equal(
            expected: new[]
            {
                expectedFirstMark,
                "am",
            },
            actual: Assert.Single(navigator.SubmittedMarks));
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnmatchedAttendanceStudents);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedAndSoloLectureLabelsRetainOneParentSequenceAndAssessmentRules(bool assessments)
    {
        await using var fixture = await Fixture.Create(
            ownLecture: true,
            ownLabs: false,
            separateLectureSources: true);
        if (assessments)
        {
            fixture.ConfigureLectureAssessments();
        }

        var navigator = fixture.Navigator(wildcard: true, combined: false);
        var plan = await fixture.Plan(
            navigator,
            new(),
            true,
            topics: new IndexedTopics());
        var firstTuesday = plan.Where(action => action.Date.DayOfWeek == DayOfWeek.Tuesday)
            .OrderBy(action => action.Date)
            .First();
        var firstWednesday = plan.Where(action => action.Date.DayOfWeek == DayOfWeek.Wednesday)
            .OrderBy(action => action.Date)
            .First();
        var expectedTuesdayPrefix = assessments ? "Atestare 1 (" : "Topic 1 (";
        Assert.StartsWith(
            expectedStartString: expectedTuesdayPrefix,
            actualString: firstTuesday.Topic);
        var expectedWednesdayPrefix = assessments ? "Atestare 2 (" : "Topic 2 (";
        Assert.StartsWith(
            expectedStartString: expectedWednesdayPrefix,
            actualString: firstWednesday.Topic);
        Assert.Contains(expectedSubstring: "IA2403", actualString: firstTuesday.Topic);
        Assert.Contains(expectedSubstring: "IA2404", actualString: firstTuesday.Topic);
        Assert.DoesNotContain(expectedSubstring: "IA2404", actualString: firstWednesday.Topic);
        Assert.Single(plan.Where(action => action.Date == firstTuesday.Date));
    }

    [Fact]
    public async Task AmbiguousAssessmentProtectsItsOrdinaryAudienceRowsEvenUnderDeletePolicy()
    {
        await using var fixture = await Fixture.Create(
            ownLecture: false,
            ownLabs: true,
            sameDayLabs: true);
        fixture.ConfigureDeletePolicy();
        var navigator = fixture.Navigator(wildcard: true, combined: false);
        navigator.Lessons.AddRange(
        [
            new(
                1,
                Date: "01.09.2026 00:00",
                ShortDate: "01.09.26 00:00",
                Mode: "laborator",
                Topic: "Atestare 1",
                Mark: "a"),
            new(
                2,
                Date: "01.09.2026 09:45",
                ShortDate: "01.09.26 09:45",
                Mode: "laborator",
                Topic: "Existing lab",
                Mark: "am"),
        ]);
        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            true);
        Assert.Empty(plan);
        Assert.Contains(diagnostics.Items, item => item.Kind == RegistrySyncDiagnosticKind.AmbiguousRegistryAssessment);
        Assert.Equal(expected: 0, actual: navigator.DeleteCalls);
    }

    private sealed class IndexedTopics : ILessonTopics
    {
        public string? Get(in AttendanceLookupKey key) => "Topic " + (key.DayIndex + 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdditionalCoursesRostersShareSourceAndReceiveTheirOwnAttendance(bool overlap)
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: false,
            combined: false,
            includeAdditionalCourses: true);
        navigator.UseSyntheticRoster = true;
        navigator.Rosters[navigator.Group.Uri] = overlap ? ["Synthetic Alpha", "Synthetic Beta"] : ["Synthetic Alpha"];
        navigator.Rosters[new("https://registry.test/se-group")] =
            overlap ? ["Synthetic Alpha", "Synthetic Beta"] : ["Synthetic Beta"];
        var diagnostics = new RegistrySyncDiagnostics();

        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            true,
            fixture.Attendance(sameAudience: true));
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind is RegistrySyncDiagnosticKind.AmbiguousRegistryDestination
                or RegistrySyncDiagnosticKind.UnmatchedAttendanceStudents
                or RegistrySyncDiagnosticKind.AttendanceStudentsNotInRegistry);
        var first = plan.Where(action => action.Destination == navigator.Group.Uri.ToString())
            .OrderBy(action => action.Date)
            .First();
        var se = plan.Where(action => action.Destination == "https://registry.test/se-group")
            .OrderBy(action => action.Date)
            .First();
        Assert.Equal(expected: first.Date, actual: se.Date);
        Assert.Equal(expected: first.Topic, actual: se.Topic);
        await first.Execute(default);
        await se.Execute(default);
        var expectedFirstMarks = overlap
            ? new[]
            {
                "a",
                "am",
            }
            : new[]
            {
                "a",
            };
        Assert.Equal(expected: expectedFirstMarks, actual: navigator.SubmittedMarks[0]);
        var expectedSecondMarks = overlap
            ? new[]
            {
                "a",
                "am",
            }
            : new[]
            {
                "am",
            };
        Assert.Equal(expected: expectedSecondMarks, actual: navigator.SubmittedMarks[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IncompleteCourseDoesNotReportStudentsAbsentFromUnscannedAdditionalRoster(bool failRead)
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: false,
            combined: false,
            includeAdditionalCourses: true);
        navigator.Rosters[navigator.Group.Uri] = ["Synthetic Alpha"];
        navigator.Rosters[new("https://registry.test/se-group")] = ["Synthetic Beta"];
        if (failRead)
        {
            navigator.FailReadUri = new("https://registry.test/se-group");
        }

        var diagnostics = new RegistrySyncDiagnostics();

        var task = fixture.PlanIncrementally(
            navigator,
            diagnostics,
            fixture.Attendance(sameAudience: true),
            _ => Task.FromResult(failRead));
        if (failRead)
        {
            await Assert.ThrowsAsync<IOException>(() => task);
        }
        else
        {
            await task;
        }

        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind is RegistrySyncDiagnosticKind.UnmatchedAttendanceStudents
                or RegistrySyncDiagnosticKind.AttendanceStudentsNotInRegistry);
        if (!failRead)
        {
            Assert.DoesNotContain(new Uri("https://registry.test/se-group"), navigator.ReadUris);
        }
    }

    [Fact]
    public async Task OrdinaryCoverageCannotAuthorizeCleanupOfUnresolvedAdditionalCoursesLabs()
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: false,
            combined: false,
            includeAllExplicitDestinations: true);
        var broad = fixture.Navigator(wildcard: true, combined: false).Group;

        navigator.ExtraGroups.Add(new GroupLink(
            broad.Groups,
            broad.GroupPartition,
            uri: new Uri("https://registry.test/se-fallback"),
            evaluationUri: broad.EvaluationUri,
            isAdditionalCourses: true));
        for (var parentIndex = 0; parentIndex < broad.Groups.Value.Count; parentIndex++)
        {
            for (var duplicate = 0; duplicate < 2; duplicate++)
            {
                navigator.ExtraGroups.Add(new(
                    new FoundGroups
                    {
                        Value = [broad.Groups.Value[parentIndex]],
                        IsWildcard = false,
                    },
                    broad.GroupPartition,
                    uri: new Uri($"https://registry.test/se-{parentIndex}-{duplicate}"),
                    evaluationUri: broad.EvaluationUri,
                    isAdditionalCourses: true));
            }
        }

        var diagnostics = new RegistrySyncDiagnostics();
        await fixture.Cleanup(
            navigator,
            diagnostics,
            _ => throw new InvalidOperationException("Unexpected cleanup"),
            default);
        Assert.Equal(expected: 0, actual: navigator.Reads);
        Assert.Contains(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.RegistryLabRoutingUnresolved);
    }

    [Fact]
    public async Task UnresolvedRosterVariantDefersCourseStudentAbsenceReports()
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        var navigator = fixture.Navigator(
            wildcard: false,
            combined: false,
            includeAdditionalCourses: true);
        var ordinary = navigator.Group;

        navigator.ExtraGroups.Add(new GroupLink(
            ordinary.Groups,
            ordinary.GroupPartition,
            uri: new Uri("https://registry.test/ordinary-duplicate"),
            evaluationUri: ordinary.EvaluationUri));
        navigator.Rosters[new("https://registry.test/se-group")] = ["Synthetic Alpha"];
        var diagnostics = new RegistrySyncDiagnostics();

        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            true,
            fixture.Attendance(sameAudience: true));
        Assert.NotEmpty(plan);
        Assert.Contains(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.AmbiguousRegistryDestination);
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind is RegistrySyncDiagnosticKind.UnmatchedAttendanceStudents
                or RegistrySyncDiagnosticKind.AttendanceStudentsNotInRegistry);
        Assert.DoesNotContain(ordinary.Uri, navigator.ReadUris);

        // Reusing a diagnostic collector must not make a repeated unresolved route look complete.
        _ = await fixture.Plan(
            navigator,
            diagnostics,
            true,
            fixture.Attendance(sameAudience: true));
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind is RegistrySyncDiagnosticKind.UnmatchedAttendanceStudents
                or RegistrySyncDiagnosticKind.AttendanceStudentsNotInRegistry);
    }

    [Fact]
    public async Task CombinedDestinationMergesSameSpacetimeCursAndLabSessionsAndPreservesPartialAttendance()
    {
        var builder = new ScheduleBuilder();
        builder.GroupParseContext = GroupParseContext.Create(new()
        {
            CurrentStudyYear = new(2026),
        });
        var course = builder.Course("Securitatea aplicațiilor web și mobile");
        var i2401 = builder.Group("I2401");
        var ia2401 = builder.Group("IA2401");
        var ia2402 = builder.Group("IA2402");
        var teacher = builder.Teacher("Anton Curmanschii");
        var cursRoom = builder.Room("214/4");
        var labRoom = builder.Room("251/4");

        builder.RegularLesson(lesson =>
        {
            lesson.Course(course);
            lesson.Group(i2401);
            lesson.Type(LessonType.Curs);
            lesson.DayOfWeek(DayOfWeek.Friday);
            lesson.TimeSlot(new TimeSlot(4));
            lesson.Room(cursRoom);
            lesson.Teacher(teacher);
        });
        builder.RegularLesson(lesson =>
        {
            lesson.Course(course);
            lesson.Groups([ia2401, ia2402]);
            lesson.Specialization(Specialization.DezvoltareaAplicatiilor);
            lesson.Type(LessonType.Curs);
            lesson.DayOfWeek(DayOfWeek.Friday);
            lesson.TimeSlot(new TimeSlot(4));
            lesson.Room(cursRoom);
            lesson.Teacher(teacher);
        });
        builder.RegularLesson(lesson =>
        {
            lesson.Course(course);
            lesson.Group(i2401);
            lesson.Type(LessonType.Lab);
            lesson.DayOfWeek(DayOfWeek.Friday);
            lesson.TimeSlot(new TimeSlot(5));
            lesson.Room(labRoom);
            lesson.Teacher(teacher);
        });
        builder.RegularLesson(lesson =>
        {
            lesson.Course(course);
            lesson.Groups([ia2401, ia2402]);
            lesson.Specialization(Specialization.DezvoltareaAplicatiilor);
            lesson.Type(LessonType.Lab);
            lesson.DayOfWeek(DayOfWeek.Friday);
            lesson.TimeSlot(new TimeSlot(5));
            lesson.Room(labRoom);
            lesson.Teacher(teacher);
        });

        var schedule = builder.Build();
        var services = new ServiceCollection();
        AppConfiguration.ConfigureServices(services);
        FixedSchedule.Register(services, schedule);
        await using var provider = AppConfiguration.BuildServiceProvider(services);
        AppConfiguration.ConfigureLayeredConfig(provider);
        var unusedSource = new ScheduleSource(DataDirectory: AppContext.BaseDirectory);
        var owner = new TeacherLayerConfig
        {
            TeacherName = NameHelper.Parse(TestProfiles.Owner),
        };
        await using var scope = await HostScope<LoadedSchedule>.Open(
            provider,
            inputs => inputs.Add(unusedSource)
                .Add(owner),
            CancellationToken.None);

        var combinedUri = new Uri("https://registry.test/i-ia24-sawm");
        var combinedEvalUri = new Uri("https://registry.test/i-ia24-sawm-eval");
        var combinedPartition = new GroupPartitionKey(SubGroup.All, Specialization.DezvoltareaAplicatiilor);
        var combinedLink = new GroupLink(
            new FoundGroups
            {
                Value = [i2401, ia2401, ia2402],
                IsWildcard = true,
                IsCombined = true,
            },
            combinedPartition,
            uri: combinedUri,
            evaluationUri: combinedEvalUri);
        var navigator = new Navigator(course, combinedLink, []);
        navigator.UseSyntheticRoster = true;
        navigator.Rosters[combinedLink.Uri] = ["Student Unu", "Student Doi"];

        // Supply attendance ONLY for the DA cohort (IA2401+IA2402), leaving I2401 (member 0) empty.
        var attendanceBuilder = new AllStudentAttendanceListBuilder();
        var labKey = new StudentsLookupKey(
            groups: [ia2401, ia2402],
            groupPartition: combinedPartition,
            courseId: course,
            lessonType: LessonType.Lab);
        attendanceBuilder.List(
            labKey,
            list =>
            {
                var student = list.Student(NameHelper.Parse("Student Doi"));
                student.Day(Attendance.MotivatedAbsent);
            });
        var attendance = attendanceBuilder.Build();

        var diagnostics = new RegistrySyncDiagnostics();
        var handler = scope.ServiceProvider.GetRequiredService<AddLessonsToOnlineRegistryTaskHandler>();
        var lessonFilterProvider = scope.ServiceProvider.GetRequiredService<CurrentTeacherLessonFilterProvider>();
        var lessonFilter = lessonFilterProvider.Get();
        var plan = await handler.Plan(
            new()
            {
                Navigator = navigator,
                Attendance = attendance,
                HasAttendanceSources = true,
                LessonTopics = new IndexedTopics(),
                Semester = Semester.Sem1,
                Diagnostics = diagnostics,
                LessonFilter = lessonFilter,
            },
            explicitApply: true);

        var firstFridayDate = plan.Min(action => action.Date.Date);
        var firstDayActions = plan
            .Where(action => action.Date.Date == firstFridayDate)
            .OrderBy(action => action.Date)
            .ToArray();

        // Exactly 2 physical sessions (1 Curs + 1 Lab), not 4 duplicates.
        Assert.Equal(expected: 2, actual: firstDayActions.Length);
        Assert.Contains(expectedSubstring: "I2401 (ro)", actualString: firstDayActions[0].Topic);
        Assert.Contains(expectedSubstring: "IA2401 (ro), IA2402 (ro)", actualString: firstDayActions[0].Topic);
        Assert.Contains(expectedSubstring: "I2401 (ro)", actualString: firstDayActions[1].Topic);
        Assert.Contains(expectedSubstring: "IA2401 (ro), IA2402 (ro)", actualString: firstDayActions[1].Topic);

        // Execute the merged Lab action and verify IA2401/IA2402 attendance survived even though I2401 had none.
        await firstDayActions[1].Execute(CancellationToken.None);
        Assert.Equal(
            expected: new[] { "", "am" },
            actual: Assert.Single(navigator.SubmittedMarks));
    }

    [Theory]
    [InlineData("curs")]
    [InlineData("")]
    public async Task SuppressedRemoteLectureOnIndividualListIsProtectedFromDeleteAndOverwrite(string remoteMode)
    {
        await using var fixture = await Fixture.Create(ownLecture: true, ownLabs: true);
        fixture.ConfigureDeletePolicy();
        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true);
        // Existing remote lecture on the individual IA2403 list at Tuesday 08:00 (01.09.2026)
        // must be protected (neither deleted nor overwritten by the Tuesday 09:45 lab)
        // when #235 routes the shared lecture to the broad IA24 list.
        navigator.Lessons.Add(new(
            1,
            Date: "01.09.2026 08:00",
            ShortDate: "01.09.26 08:00",
            Mode: remoteMode,
            Topic: "Legacy duplicate lecture",
            Mark: "a"));

        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(navigator, diagnostics, explicitApply: true);

        var explicitActions = plan
            .Where(action => action.Destination == "https://registry.test/explicit-group")
            .ToArray();
        Assert.NotEmpty(explicitActions);
        var legacyLectureTime = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        // No Delete and no Update targeting the legacy lecture timestamp on the individual list.
        Assert.DoesNotContain(explicitActions, action => action.Kind == RegistrySyncActionKind.Delete);
        Assert.DoesNotContain(
            explicitActions,
            action => action.Date == legacyLectureTime);

        // The shared lecture must still be routed to the broad shared list.
        var sharedActions = plan
            .Where(action => action.Destination == navigator.Group.Uri.ToString())
            .ToArray();
        Assert.Contains(
            sharedActions,
            action => action.Date == legacyLectureTime);
    }

    [Fact]
    public async Task LessonChangesRewriteTimelineBindDatedMixedAttendanceAndOrderTopicsChronologically()
    {
        await using var fixture = await Fixture.Create(ownLecture: true, ownLabs: true);
        fixture.ConfigureLessonChanges(
        [
            new()
            {
                Id = "skip-lab-1",
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Course = "Synthetic elective",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
            new()
            {
                Id = "reschedule-lab-2",
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    Course = "Synthetic elective",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 8),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 10),
                    Time = new TimeOnly(
                        hour: 11,
                        minute: 30),
                },
            },
            new()
            {
                Id = "extra-lab",
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    Course = "Synthetic elective",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 3),
                    Time = new TimeOnly(
                        hour: 13,
                        minute: 15),
                },
            },
        ]);

        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true);
        navigator.UseSyntheticRoster = true;
        navigator.Rosters[navigator.Group.Uri] = ["Synthetic Alpha"];
        navigator.Rosters[new Uri("https://registry.test/explicit-group")] = ["Synthetic Alpha"];
        var attendance = fixture.DatedMixedAttendanceForFirstGroup();
        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            explicitApply: true,
            attendance: attendance,
            topics: new NumberedTopics());

        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnmatchedAttendanceDate);

        var explicitLabActions = plan
            .Where(action => action.Destination == "https://registry.test/explicit-group")
            .OrderBy(action => action.Date)
            .ToArray();

        Assert.NotEmpty(explicitLabActions);
        // 01.09 lab was skipped; 03.09 13:15 extra becomes topic 1; 10.09 11:30 rescheduled becomes topic 2.
        Assert.DoesNotContain(
            explicitLabActions,
            action => action.Date == new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        Assert.Equal(
            expected: new DateTime(
                year: 2026,
                month: 9,
                day: 3,
                hour: 13,
                minute: 15,
                second: 0),
            actual: explicitLabActions[0].Date);
        Assert.Equal(expected: "Topic 1", actual: explicitLabActions[0].Topic);
        Assert.Equal(expected: 1, actual: explicitLabActions[0].AttendanceCount);

        Assert.Equal(
            expected: new DateTime(
                year: 2026,
                month: 9,
                day: 10,
                hour: 11,
                minute: 30,
                second: 0),
            actual: explicitLabActions[1].Date);
        Assert.Equal(expected: "Topic 2", actual: explicitLabActions[1].Topic);
        Assert.Equal(expected: 1, actual: explicitLabActions[1].AttendanceCount);

        await explicitLabActions[0].Execute(CancellationToken.None);
        await explicitLabActions[1].Execute(CancellationToken.None);

        var firstLectureAction = Assert.Single(
            plan,
            action => action.Destination == navigator.Group.Uri.ToString()
                && action.Date == new DateTime(
                    year: 2026,
                    month: 9,
                    day: 1,
                    hour: 8,
                    minute: 0,
                    second: 0));
        await firstLectureAction.Execute(CancellationToken.None);

        Assert.Equal(expected: 3, actual: navigator.SubmittedMarks.Count);
        Assert.Equal(expected: ["a"], actual: navigator.SubmittedMarks[0]);
        Assert.Equal(expected: ["am"], actual: navigator.SubmittedMarks[1]);
        Assert.Equal(expected: ["a"], actual: navigator.SubmittedMarks[2]);
    }

    [Fact]
    public async Task SuppressedLectureMovedByLessonChangeStillProtectsOriginalTimestampRow()
    {
        await using var fixture = await Fixture.Create(ownLecture: true, ownLabs: true);
        fixture.ConfigureDeletePolicy();
        fixture.ConfigureLessonChanges(
        [
            new()
            {
                Id = "move-lecture-1",
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    Course = "Synthetic elective",
                    LessonType = LessonType.Curs,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 3),
                },
            },
        ]);

        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true);
        var explicitUri = new Uri("https://registry.test/explicit-group");
        navigator.LessonsByUri[explicitUri] =
        [
            new(
                1,
                Date: "01.09.2026 08:00",
                ShortDate: "01.09.26 08:00",
                Mode: "",
                Topic: "Legacy duplicate lecture",
                Mark: "a"),
        ];

        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(navigator, diagnostics, explicitApply: true);

        var explicitActions = plan
            .Where(action => action.Destination == explicitUri.ToString())
            .ToArray();
        Assert.NotEmpty(explicitActions);
        Assert.DoesNotContain(explicitActions, action => action.Kind == RegistrySyncActionKind.Delete);
        Assert.DoesNotContain(explicitActions, action => action.Kind == RegistrySyncActionKind.Update);
    }

    [Theory]
    [InlineData("", RegistrySyncActionKind.Create)]
    [InlineData("laborator", RegistrySyncActionKind.Update)]
    public async Task CoincidentRescheduledLabDoesNotReleaseUnspecifiedSuppressedLectureRow(
        string remoteMode,
        RegistrySyncActionKind expectedKind)
    {
        await using var fixture = await Fixture.Create(ownLecture: true, ownLabs: true);
        fixture.ConfigureDeletePolicy();
        fixture.ConfigureLessonChanges(
        [
            new()
            {
                Id = "move-lab-onto-lecture",
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    Course = "Synthetic elective",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                    Time = new TimeOnly(
                        hour: 8,
                        minute: 0),
                },
            },
        ]);

        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true);
        var explicitUri = new Uri("https://registry.test/explicit-group");
        navigator.LessonsByUri[explicitUri] =
        [
            new(
                1,
                Date: "01.09.2026 08:00",
                ShortDate: "01.09.26 08:00",
                Mode: remoteMode,
                Topic: "Existing row",
                Mark: "a"),
        ];

        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(navigator, diagnostics, explicitApply: true);

        var slotTime = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var slotAction = Assert.Single(
            plan,
            action => action.Destination == explicitUri.ToString()
                && action.Date == slotTime);
        Assert.Equal(expected: expectedKind, actual: slotAction.Kind);
    }

    [Fact]
    public async Task MergedSessionAppliesNonRepresentativeAssessmentRuleAndReportsConflicts()
    {
        await using var fixture = await Fixture.Create(
            ownLecture: false,
            ownLabs: true,
            jointMergedLabs: true);
        var assessmentDate = new DateOnly(
            year: 2026,
            month: 9,
            day: 8);
        fixture.ConfigureAssessments(
        [
            new()
            {
                Course = "Synthetic elective",
                Group = "IA2404",
                Specialization = "DezvoltareaAplicatiilor",
                LessonType = LessonType.Lab,
                Dates = [assessmentDate],
            },
        ]);

        var navigator = fixture.Navigator(wildcard: true, combined: false);
        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(navigator, diagnostics, explicitApply: false);
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.AmbiguousRegistryAssessment);

        var assessmentAction = Assert.Single(
            plan,
            action => DateOnly.FromDateTime(action.Date) == assessmentDate);
        Assert.Contains(
            expectedSubstring: "Atestare 1",
            actualString: assessmentAction.Topic,
            StringComparison.Ordinal);

        // Now add a conflicting assessment rule for the representative member on a different date.
        var conflictingDate = new DateOnly(
            year: 2026,
            month: 9,
            day: 15);
        fixture.ConfigureAssessments(
        [
            new()
            {
                Course = "Synthetic elective",
                Group = "IA2403",
                Specialization = "DezvoltareaAplicatiilor",
                LessonType = LessonType.Lab,
                Dates = [conflictingDate],
            },
            new()
            {
                Course = "Synthetic elective",
                Group = "IA2404",
                Specialization = "DezvoltareaAplicatiilor",
                LessonType = LessonType.Lab,
                Dates = [assessmentDate],
            },
        ]);

        var conflictDiagnostics = new RegistrySyncDiagnostics();
        var conflictPlan = await fixture.Plan(navigator, conflictDiagnostics, explicitApply: false);
        Assert.Contains(
            conflictDiagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.AmbiguousRegistryAssessment);
        Assert.Empty(conflictPlan);
    }

    [Fact]
    public async Task MergedSessionUsesEachMembersOwnTopicSequenceIndex()
    {
        await using var fixture = await Fixture.Create(
            ownLecture: false,
            ownLabs: true,
            jointMergedLabs: true,
            secondGroupEarlierSoloLab: true);
        var navigator = fixture.Navigator(wildcard: true, combined: false);
        var diagnostics = new RegistrySyncDiagnostics();
        var topics = new SecondGroupOnlyNumberedTopics(fixture.SecondGroup);
        var plan = await fixture.Plan(
            navigator,
            diagnostics,
            explicitApply: false,
            topics: topics);

        var tuesdayActions = plan
            .Where(action => DateOnly.FromDateTime(action.Date) == new DateOnly(
                year: 2026,
                month: 9,
                day: 1))
            .OrderBy(action => action.Date)
            .ToArray();
        Assert.Equal(expected: 2, actual: tuesdayActions.Length);
        // 08:00 is IA2404 solo lab (index 0 -> B-Topic-1); 09:45 is joint IA2403+IA2404 lab (IA2404 index 1 -> B-Topic-2).
        Assert.Contains(
            expectedSubstring: "B-Topic-1",
            actualString: tuesdayActions[0].Topic,
            StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "B-Topic-2",
            actualString: tuesdayActions[1].Topic,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleRemoteCursOnSuppressedIndividualListIsProtectedFromDeletion()
    {
        await using var fixture = await Fixture.Create(ownLecture: true, ownLabs: true);
        fixture.ConfigureDeletePolicy();
        var navigator = fixture.Navigator(
            wildcard: true,
            combined: false,
            includeExplicitDestination: true);
        var explicitUri = new Uri("https://registry.test/explicit-group");
        // Remote Curs row from an earlier schedule revision (different date/time than current Tuesday 08:00 Curs).
        navigator.LessonsByUri[explicitUri] =
        [
            new(
                1,
                Date: "02.09.2026 11:30",
                ShortDate: "02.09.26 11:30",
                Mode: "curs",
                Topic: "Earlier schedule lecture",
                Mark: "a"),
        ];

        var diagnostics = new RegistrySyncDiagnostics();
        var plan = await fixture.Plan(navigator, diagnostics, explicitApply: true);
        var explicitActions = plan
            .Where(action => action.Destination == explicitUri.ToString())
            .ToArray();
        Assert.NotEmpty(explicitActions);
        Assert.DoesNotContain(explicitActions, action => action.Kind == RegistrySyncActionKind.Delete);
    }

    [Fact]
    public async Task NonRepresentativeMemberAssessmentCannotReserveRepresentativeSoloLab()
    {
        // IA2403 and IA2404 share the Tuesday lab; an Extra adds an IA2403-only lab on
        // Wednesday, September 16. IA2404 does not meet that day, so its assessment is invalid.
        await using var fixture = await Fixture.Create(
            ownLecture: false,
            ownLabs: true,
            jointMergedLabs: true);
        var soloLabDate = new DateOnly(
            year: 2026,
            month: 9,
            day: 16);
        fixture.ConfigureLessonChanges(
        [
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    Course = "Synthetic elective",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = soloLabDate,
                },
            },
        ]);
        fixture.ConfigureAssessments(
        [
            new()
            {
                Course = "Synthetic elective",
                Group = "IA2404",
                Specialization = "DezvoltareaAplicatiilor",
                LessonType = LessonType.Lab,
                Dates = [soloLabDate],
            },
        ]);

        var navigator = fixture.Navigator(wildcard: true, combined: false);
        var exception = await Assert.ThrowsAsync<AmbiguousAssessmentDateLessonException>(() =>
            fixture.Plan(navigator, new RegistrySyncDiagnostics(), explicitApply: false));
        Assert.Equal(expected: 0, actual: exception.MatchCount);
    }

    [Fact]
    public async Task NonRepresentativeMergedMemberInvalidAssessmentDateThrows()
    {
        await using var fixture = await Fixture.Create(
            ownLecture: false,
            ownLabs: true,
            jointMergedLabs: true);
        // Sunday 2026-09-06 has no scheduled lab for IA2404; must throw instead of silently ignoring.
        fixture.ConfigureAssessments(
        [
            new()
            {
                Course = "Synthetic elective",
                Group = "IA2404",
                Specialization = "DezvoltareaAplicatiilor",
                LessonType = LessonType.Lab,
                Dates =
                [
                    new(
                        year: 2026,
                        month: 9,
                        day: 6),
                ],
            },
        ]);

        var navigator = fixture.Navigator(wildcard: true, combined: false);
        var diagnostics = new RegistrySyncDiagnostics();
        await Assert.ThrowsAsync<AmbiguousAssessmentDateLessonException>(() =>
            fixture.Plan(navigator, diagnostics, explicitApply: false));
    }

    [Fact]
    public async Task MergedLectureSessionPreservesMasterLabelOrderingAndReconcilesExistingRemoteRow()
    {
        await using var fixture = await Fixture.Create(
            ownLecture: true,
            ownLabs: false,
            threeGroupInterleavedMergedLecture: true);

        // Master formatted L1=[IA2401, IA2403] + L2=[IA2402] as whole labels sorted ordinally:
        // "IA2401 (ro), IA2403 (ro) /spec:DezvoltareaAplicatiilor, IA2402 (ro) /spec:DezvoltareaAplicatiilor".
        const string masterLabel =
            "IA2401 (ro), IA2403 (ro) /spec:DezvoltareaAplicatiilor, IA2402 (ro) /spec:DezvoltareaAplicatiilor";

        var navigator = fixture.Navigator(wildcard: true, combined: false);
        navigator.Lessons.Add(new(
            Id: 1,
            Date: "01.09.2026 08:00",
            ShortDate: "01.09.26 08:00",
            Mode: "curs",
            Topic: $"Topic 1 ({masterLabel})",
            Mark: "a"));

        var diagnostics = new RegistrySyncDiagnostics();
        var actions = await fixture.Plan(
            navigator,
            diagnostics,
            explicitApply: false,
            topics: new NumberedTopics());

        var sept1Actions = actions.Where(action => action.Date == new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 8,
                minute: 0,
                second: 0))
            .ToArray();
        // Existing remote row is reconciled (not duplicated with a new Create on 01.09).
        Assert.DoesNotContain(sept1Actions, action => action.Kind == RegistrySyncActionKind.Create);

        var firstCreate = actions.First(action => action.Kind == RegistrySyncActionKind.Create);
        Assert.EndsWith(
            expectedEndString: $"({masterLabel})",
            actualString: firstCreate.Topic,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnrelatedLessonChangeRuleDoesNotAlterUnaffectedLectureLabels()
    {
        await using var baselineFixture = await Fixture.Create(
            ownLecture: true,
            ownLabs: true,
            oneTimeCoOccurringLecture: true);
        var baselineNavigator = baselineFixture.Navigator(wildcard: true, combined: false);
        var baselineDiagnostics = new RegistrySyncDiagnostics();
        var baselineActions = await baselineFixture.Plan(
            baselineNavigator,
            baselineDiagnostics,
            explicitApply: false);
        var baselineCursTopics = baselineActions
            .Where(action => action.Date.Hour == 8)
            .Select(action => new PlannedTopic(action.Date, action.Topic))
            .ToArray();

        await using var changedFixture = await Fixture.Create(
            ownLecture: true,
            ownLabs: true,
            oneTimeCoOccurringLecture: true);
        changedFixture.ConfigureLessonChanges(
        [
            new()
            {
                Id = "unrelated-lab-skip",
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Course = "Synthetic elective",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
        ]);
        var changedNavigator = changedFixture.Navigator(wildcard: true, combined: false);
        var changedDiagnostics = new RegistrySyncDiagnostics();
        var changedActions = await changedFixture.Plan(
            changedNavigator,
            changedDiagnostics,
            explicitApply: false);
        var changedCursTopics = changedActions
            .Where(action => action.Date.Hour == 8)
            .Select(action => new PlannedTopic(action.Date, action.Topic))
            .ToArray();

        Assert.NotEmpty(baselineCursTopics);
        Assert.Equal(expected: baselineCursTopics, actual: changedCursTopics);
    }

    [Fact]
    public async Task SkipRuleOnAlreadyPublishedRowReconcilesWithoutDuplicateAndHonorsExtraPolicy()
    {
        await using var fixture = await Fixture.Create(ownLecture: false, ownLabs: true);
        fixture.ConfigureLessonChanges(
        [
            new()
            {
                Id = "skip-first-lab",
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Course = "Synthetic elective",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
        ]);

        var navigator = fixture.Navigator(wildcard: false, combined: false);
        navigator.Lessons.Add(new(
            Id: 1,
            Date: "01.09.2026 09:45",
            ShortDate: "01.09.26 09:45",
            Mode: "laborator",
            Topic: "Topic 1",
            Mark: "a"));

        var diagnostics = new RegistrySyncDiagnostics();
        var actions = await fixture.Plan(
            navigator,
            diagnostics,
            explicitApply: false,
            topics: new NumberedTopics());

        var sept1Action = actions.Where(action => action.Date.Date == new DateTime(
                year: 2026,
                month: 9,
                day: 1))
            .ToArray();
        Assert.Empty(sept1Action);

        // Positional reconciliation rewrites the previously published 01.09 row to the first remaining lab (08.09)
        // instead of creating a duplicate column.
        var sept8Action = Assert.Single(
            actions,
            action => action.Date == new DateTime(
                year: 2026,
                month: 9,
                day: 8,
                hour: 9,
                minute: 45,
                second: 0));
        Assert.Equal(expected: RegistrySyncActionKind.Update, actual: sept8Action.Kind);
        Assert.Equal(expected: "Topic 1", actual: sept8Action.Topic);
    }

    private readonly record struct PlannedTopic(DateTime Date, string? Topic);

    private sealed class Fixture : IAsyncDisposable
    {
        private static readonly GroupPartitionKey Partition = new(SubGroup.All, Specialization.DezvoltareaAplicatiilor);

        private readonly ServiceProvider _provider;
        private readonly HostScope<LoadedSchedule> _scope;
        private readonly CourseId _course;
        private readonly LessonGroups _parents;
        private readonly GroupPartitionKey _partition = Partition;

        private Fixture(
            ServiceProvider provider,
            HostScope<LoadedSchedule> scope,
            CourseId course,
            LessonGroups parents)
        {
            _provider = provider;
            _scope = scope;
            _course = course;
            _parents = parents;
        }

        public GroupId SecondGroup => _parents[1];

        public static async Task<Fixture> Create(
            bool ownLecture,
            bool ownLabs,
            bool separateLectureSources = false,
            bool sameDayLabs = false,
            bool jointMergedLabs = false,
            bool secondGroupEarlierSoloLab = false,
            bool threeGroupInterleavedMergedLecture = false,
            bool oneTimeCoOccurringLecture = false)
        {
            var builder = new ScheduleBuilder();
            builder.GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            });
            var course = builder.Course("Synthetic elective");
            LessonGroups parents = threeGroupInterleavedMergedLecture
                ? [builder.Group("IA2401"), builder.Group("IA2402"), builder.Group("IA2403")]
                : [builder.Group("IA2403(ru)"), builder.Group("IA2404(ru)")];
            var teacher = builder.Teacher("Anton Curmanschii");
            var other = builder.Teacher("Another Lecturer");
            if (threeGroupInterleavedMergedLecture)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Groups([parents[0], parents[2]]);
                    lesson.Specialization(Partition.Specialization);
                    lesson.Type(LessonType.Curs);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(TimeSlot.First);
                    lesson.Teacher(teacher);
                });
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(parents[1]);
                    lesson.Specialization(Partition.Specialization);
                    lesson.Type(LessonType.Curs);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(TimeSlot.First);
                    lesson.Teacher(teacher);
                });
            }
            else if (oneTimeCoOccurringLecture)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(parents[0]);
                    lesson.Specialization(Partition.Specialization);
                    lesson.Type(LessonType.Curs);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(TimeSlot.First);
                    lesson.Teacher(teacher);
                });
                var oneTime = builder.OneTimeLesson();
                oneTime.Course(course);
                oneTime.Group(parents[1]);
                oneTime.Specialization(Partition.Specialization);
                oneTime.Type(LessonType.Curs);
                oneTime.Teacher(teacher);
                oneTime.Date(new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 1));
                oneTime.TimeSlot(TimeSlot.First);
            }
            else
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    if (separateLectureSources)
                    {
                        lesson.Group(parents[0]);
                    }
                    else
                    {
                        lesson.Groups([.. parents]);
                    }

                    lesson.Specialization(Partition.Specialization);
                    lesson.Type(LessonType.Curs);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(TimeSlot.First);
                    var lectureTeacher = ownLecture ? teacher : other;
                    lesson.Teacher(lectureTeacher);
                });
            }
            foreach (var group in parents)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(group);
                    lesson.Specialization(Partition.Specialization);
                    lesson.Type(LessonType.Lab);
                    DayOfWeek LabDay()
                    {
                        if (group == parents[0])
                        {
                            return DayOfWeek.Tuesday;
                        }

                        if (sameDayLabs || jointMergedLabs)
                        {
                            return DayOfWeek.Tuesday;
                        }

                        return DayOfWeek.Friday;
                    }

                    int LabSlotIndex()
                    {
                        if (!sameDayLabs || jointMergedLabs)
                        {
                            return 1;
                        }

                        if (group == parents[1])
                        {
                            return 2;
                        }

                        return 1;
                    }

                    var labDay = LabDay();
                    var labSlotIndex = LabSlotIndex();
                    var labTeacher = ownLabs ? teacher : other;
                    lesson.DayOfWeek(labDay);
                    lesson.TimeSlot(new TimeSlot(labSlotIndex));
                    lesson.Teacher(labTeacher);
                });
            }
            if (secondGroupEarlierSoloLab)
            {
                var soloLabTeacher = ownLabs ? teacher : other;
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(parents[1]);
                    lesson.Specialization(Partition.Specialization);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(TimeSlot.First);
                    lesson.Teacher(soloLabTeacher);
                });
            }
            if (separateLectureSources)
            {
                foreach (var (group, day) in new[]
                         {
                             (Group: parents[1], Day: DayOfWeek.Tuesday),
                             (Group: parents[0], Day: DayOfWeek.Wednesday),
                         })
                {
                    builder.RegularLesson(lesson =>
                    {
                        lesson.Course(course);
                        lesson.Group(group);
                        lesson.Specialization(Partition.Specialization);
                        lesson.Type(LessonType.Curs);
                        lesson.DayOfWeek(day);
                        lesson.TimeSlot(TimeSlot.First);
                        lesson.Teacher(teacher);
                    });
                }
            }
            var schedule = builder.Build();
            var services = new ServiceCollection();
            AppConfiguration.ConfigureServices(services);
            FixedSchedule.Register(services, schedule);
            var provider = AppConfiguration.BuildServiceProvider(services);
            AppConfiguration.ConfigureLayeredConfig(provider);
            // The fixed schedule reads no source; the bridge still takes one.
            var unusedSource = new ScheduleSource(DataDirectory: AppContext.BaseDirectory);
            var owner = new TeacherLayerConfig
            {
                TeacherName = NameHelper.Parse(TestProfiles.Owner),
            };
            var scope = await HostScope<LoadedSchedule>.Open(
                provider,
                inputs => inputs.Add(unusedSource)
                    .Add(owner),
                CancellationToken.None);
            return new(
                provider,
                scope,
                course,
                parents);
        }

        public Navigator Navigator(
            bool wildcard,
            bool combined,
            bool includeExplicitDestination = false,
            bool includeAllExplicitDestinations = false,
            bool includeAdditionalCourses = false)
        {
            var groupEvaluationUri = new Uri("https://registry.test/evaluation");

            var group = new GroupLink(
                new FoundGroups
                {
                    Value = wildcard ? _parents : [_parents[0]],
                    IsWildcard = wildcard,
                    IsCombined = combined,
                },
                _partition,
                uri: new Uri("https://registry.test/group"),
                evaluationUri: groupEvaluationUri);

            var explicitEvaluationUri = new Uri("https://registry.test/explicit-evaluation");

            GroupLink[] additional = includeExplicitDestination
                ?
                [
                    new(
                        new FoundGroups
                        {
                            Value = [_parents[0]],
                            IsWildcard = false,
                        },
                        _partition,
                        uri: new Uri("https://registry.test/explicit-group"),
                        evaluationUri: explicitEvaluationUri),
                ]
                : [];
            if (includeAllExplicitDestinations)
            {
                var otherExplicitEvaluationUri = new Uri("https://registry.test/other-explicit-evaluation");

                additional =
                [
                    .. additional, new(
                        new FoundGroups
                        {
                            Value = [_parents[1]],
                            IsWildcard = false,
                        },
                        _partition,
                        uri: new Uri("https://registry.test/other-explicit-group"),
                        evaluationUri: otherExplicitEvaluationUri),
                ];
            }

            if (includeAdditionalCourses)
            {
                var additionalCoursesEvaluationUri = new Uri("https://registry.test/se-evaluation");

                additional =
                [
                    .. additional, new(
                        group.Groups,
                        group.GroupPartition,
                        uri: new Uri("https://registry.test/se-group"),
                        evaluationUri: additionalCoursesEvaluationUri,
                        isAdditionalCourses: true),
                ];
            }

            return new(
                _course,
                group,
                additional);
        }

        public Task<IReadOnlyList<RegistrySyncAction>> Plan(
            Navigator navigator,
            RegistrySyncDiagnostics diagnostics,
            bool explicitApply,
            StudentAttendanceList? attendance = null,
            ILessonTopics? topics = null)
        {
            return _scope.ServiceProvider.GetRequiredService<AddLessonsToOnlineRegistryTaskHandler>()
                .Plan(
                    new()
                    {
                        Navigator = navigator,
                        Attendance = attendance ?? new([]),
                        HasAttendanceSources = attendance.HasValue,
                        LessonTopics = topics ?? new Topics(),
                        Semester = Semester.Sem1,
                        Diagnostics = diagnostics,
                        LessonFilter =
                            _scope.ServiceProvider.GetRequiredService<CurrentTeacherLessonFilterProvider>()
                                .Get(),
                    },
                    explicitApply: explicitApply);
        }

        public Task PlanIncrementally(
            Navigator navigator,
            RegistrySyncDiagnostics diagnostics,
            StudentAttendanceList attendance,
            Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> callback)
        {
            return _scope.ServiceProvider.GetRequiredService<AddLessonsToOnlineRegistryTaskHandler>()
                .PlanGroups(
                    new()
                    {
                        Navigator = navigator,
                        Attendance = attendance,
                        HasAttendanceSources = true,
                        LessonTopics = new Topics(),
                        Semester = Semester.Sem1,
                        Diagnostics = diagnostics,
                        LessonFilter =
                            _scope.ServiceProvider.GetRequiredService<CurrentTeacherLessonFilterProvider>()
                                .Get(),
                    },
                    callback);
        }

        public void ConfigureDeletePolicy()
        {
            _provider.GetRequiredService<TreeBuilder>().Defaults
                .Builder<RegistryConfig>()
                .ConfigureValue(config => config.ExtraLessonInstanceAction = ExtraLessonInstanceAction.Delete);
            Assert.Equal(
                expected: ExtraLessonInstanceAction.Delete,
                actual: _scope.ServiceProvider
                    .GetRequiredService<Anton.LayeredData.Retrieval.DataProvider<BuiltRegistryConfig>>()
                    .Get()!
                    .ExtraLessonInstanceAction);
        }

        public void ConfigureLectureAssessments()
        {
            _provider.GetRequiredService<TreeBuilder>().Defaults
                .Builder<RegistryConfig>()
                .ConfigureValue(config =>
                    config.Assessments =
                    [
                        new()
                        {
                            Course = "Synthetic elective",
                            Group = "IA2403",
                            Specialization = _partition.Specialization.Value,
                            LessonType = LessonType.Curs,
                            Dates =
                            [
                                new(
                                    year: 2026,
                                    month: 9,
                                    day: 1),
                                new(
                                    year: 2026,
                                    month: 9,
                                    day: 2),
                            ],
                        },
                    ]);
            Assert.Single(
                _scope.ServiceProvider
                    .GetRequiredService<Anton.LayeredData.Retrieval.DataProvider<BuiltRegistryConfig>>()
                    .Get()!
                    .Assessments);
        }

        public void ConfigureAssessments(List<RegistryAssessmentRule> assessments)
        {
            var tree = _provider.GetRequiredService<TreeBuilder>();
            var defaults = tree.Defaults;
            var registryBuilder = defaults.Builder<RegistryConfig>();
            registryBuilder.ConfigureValue(config =>
            {
                config.Assessments = assessments;
            });
        }

        public void ConfigureLessonChanges(List<LessonChangeRule> changes)
        {
            var tree = _provider.GetRequiredService<TreeBuilder>();
            var defaults = tree.Defaults;
            var lessonChangesBuilder = defaults.Builder<LessonChangesConfig>();
            lessonChangesBuilder.ConfigureValue(config =>
            {
                config.Changes = changes;
            });
        }

        public StudentAttendanceList DatedMixedAttendanceForFirstGroup()
        {
            var builder = new AllStudentAttendanceListBuilder();
            var sheet = builder.List(new StudentsLookupKey(
                [_parents[0]],
                _partition,
                _course,
                LessonType.None));
            sheet.SetSheetName("IA2403 mixed");
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 3,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 10,
                },
            ]);
            var alpha = sheet.Student(NameHelper.Parse("Synthetic Alpha"));
            alpha.Day(ScheduleLib.OnlineRegistry.Attendance.NotPresent);
            alpha.Day(ScheduleLib.OnlineRegistry.Attendance.NotPresent);
            alpha.Day(ScheduleLib.OnlineRegistry.Attendance.MotivatedAbsent);
            return builder.Build(ScheduleLib.OnlineRegistry.Attendance.None);
        }

        public StudentAttendanceList Attendance(bool sameAudience = false)
        {
            var builder = new AllStudentAttendanceListBuilder();
            var first = builder.List(new(
                [_parents[0]],
                _partition,
                _course,
                LessonType.Lab));

            var alpha = first.Student(NameHelper.Parse("Synthetic Alpha"));
            alpha.Day(ScheduleLib.OnlineRegistry.Attendance.NotPresent);
            alpha.Day(ScheduleLib.OnlineRegistry.Attendance.Present);
            var second = sameAudience
                ? first
                : builder.List(new(
                    [_parents[1]],
                    _partition,
                    _course,
                    LessonType.Lab));

            var beta = second.Student(NameHelper.Parse("Synthetic Beta"));
            beta.Day(ScheduleLib.OnlineRegistry.Attendance.MotivatedAbsent);
            beta.Day(ScheduleLib.OnlineRegistry.Attendance.NotPresent);
            return builder.Build(ScheduleLib.OnlineRegistry.Attendance.None);
        }

        public Task Cleanup(
            Navigator navigator,
            RegistrySyncDiagnostics diagnostics,
            Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
            CancellationToken token)
        {
            return _scope.ServiceProvider.GetRequiredService<AddLessonsToOnlineRegistryTaskHandler>()
                .PlanIntakeLabCleanup(
                    navigator,
                    Semester.Sem1,
                    _scope.ServiceProvider.GetRequiredService<CurrentTeacherLessonFilterProvider>()
                        .Get(),
                    diagnostics,
                    onGroupPlanned,
                    token);
        }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
        }
    }

    private sealed class Topics : ILessonTopics
    {
        public string? Get(in AttendanceLookupKey key) => key.LessonType == LessonType.Lab ? "lab" : "lecture";
    }

    private sealed class NumberedTopics : ILessonTopics
    {
        public string? Get(in AttendanceLookupKey key) => $"Topic {key.DayIndex + 1}";
    }

    private sealed class SecondGroupOnlyNumberedTopics(GroupId secondGroup) : ILessonTopics
    {
        public string? Get(in AttendanceLookupKey key)
        {
            if (key.Groups.Value.IsSingleGroup && key.Groups.Value[0] == secondGroup)
            {
                return $"B-Topic-{key.DayIndex + 1}";
            }

            return null;
        }
    }

    private sealed class Navigator(CourseId course, GroupLink group, params GroupLink[] additionalGroups)
        : IRegistrySyncNavigator
    {
        public sealed record Lesson(
            int Id,
            string Date,
            string ShortDate,
            string Mode,
            string Topic,
            string Mark);

        public List<Lesson> Lessons { get; } = [];

        public Dictionary<Uri, List<Lesson>> LessonsByUri { get; } = [];

        public bool UseSyntheticRoster { get; set; }

        public Dictionary<Uri, string[]> Rosters { get; } = [];

        public List<GroupLink> ExtraGroups { get; } = [];

        public Uri? FailReadUri { get; set; }

        public string OtherAudienceMark { get; set; } = "";

        public List<string[]> SubmittedMarks { get; } = [];

        public bool AllowDeletes { get; set; }

        public bool FailDelete { get; set; }

        public int? RefusedLessonId { get; set; }

        public bool UncertainRefusalResponse { get; set; }

        public bool UncertainSuccessfulResponse { get; set; }

        public int DeleteCalls { get; private set; }

        public void AddMixedLessons()
        {
            Lessons.AddRange(
            [
                new(
                    1,
                    Date: "01.09.2026 15:00",
                    ShortDate: "01.09.26 15:00",
                    Mode: "curs",
                    Topic: "lecture",
                    Mark: ""),
                new(
                    2,
                    Date: "04.09.2026 15:00",
                    ShortDate: "04.09.26 15:00",
                    Mode: "laborator",
                    Topic: "lab one",
                    Mark: "a"),
                new(
                    3,
                    Date: "08.09.2026 15:00",
                    ShortDate: "08.09.26 15:00",
                    Mode: "seminar",
                    Topic: "seminar",
                    Mark: "am"),
                new(
                    4,
                    Date: "11.09.2026 15:00",
                    ShortDate: "11.09.26 15:00",
                    Mode: "laborator",
                    Topic: "lab two",
                    Mark: ""),
            ]);
        }

        public GroupLink Group => group;

        public int Reads { get; private set; }

        public List<Uri> ReadUris { get; } = [];

        public Task<IEnumerable<CourseLink>> GetCourses(Semester semester)
            => Task.FromResult<IEnumerable<CourseLink>>([new(course, new Uri("https://registry.test/course"))]);

        public Task<IEnumerable<GroupLink>> GetGroups(CourseLink link)
            => Task.FromResult<IEnumerable<GroupLink>>([group, .. additionalGroups, .. ExtraGroups]);

        public async Task<IDocument> GetHtml(Uri uri)
        {
            Reads++;
            ReadUris.Add(uri);
            if (uri == FailReadUri)
            {
                throw new IOException("Synthetic roster read failure.");
            }

            if (Rosters.TryGetValue(uri, out _))
            {
                var escapedListUri = Uri.EscapeDataString(uri.ToString());
                return await new HtmlParser().ParseDocumentAsync(
                    $"<div><a href='https://registry.test/roster-add?list={escapedListUri}'>Adaugare</a></div><table><tr><th>lesson</th></tr></table>");
            }

            if (uri.AbsolutePath == "/roster-add")
            {
                var roster = Rosters[new Uri(Uri.UnescapeDataString(uri.Query[6..]))];
                var rows = string.Join(
                    "",
                    roster.Select((name, index) =>
                        $"<tr><td>{index + 1}</td><td>{name}</td><td>spec</td><td><input name='student-{index}'></td></tr>"));
                return await new HtmlParser().ParseDocumentAsync(
                    $"<form><input id='LessonDate'><select id='LessonMode'><option value='laborator'>Lab</option><option value='curs'>Curs</option></select><textarea id='LessonTopic'></textarea><table><tr><th>NN</th><th>Name</th><th>Spec</th><th>frecvența/nota</th></tr>{rows}</table></form>");
            }

            if (FailDelete && DeleteCalls != 0 && uri == group.Uri)
            {
                throw new IOException("Synthetic confirmation read failure.");
            }

            if (LessonsByUri.TryGetValue(uri, out var uriLessons))
            {
                if (uriLessons.Count != 0)
                {
                    var rows = string.Join(
                        "",
                        uriLessons.Select(lesson =>
                            $"<tr><td><a href='https://registry.test/details/{lesson.Id}'>{lesson.Date}</a> {lesson.Mode}</td><td>1 {lesson.Topic}</td><td><a href='https://registry.test/edit/{lesson.Id}'>edit</a></td></tr>"));
                    var headers = string.Join("", uriLessons.Select(lesson => $"<th>{lesson.ShortDate}, {lesson.Mode}</th>"));
                    var marks = string.Join("", uriLessons.Select(lesson => $"<td>{lesson.Mark}</td>"));
                    return await new HtmlParser().ParseDocumentAsync(
                        $"<div><a href='https://registry.test/add'>Adaugare</a></div><table><tr><th>lesson</th></tr>{rows}</table><table><tr><th>NN</th><th>Name</th><th>Spec</th>{headers}</tr><tr><td>1</td><td>Synthetic Student</td><td>spec</td>{marks}</tr></table>");
                }
            }

            if (Lessons.Count != 0 && uri == group.Uri)
            {
                var rows = string.Join(
                    "",
                    Lessons.Select(lesson =>
                        $"<tr><td><a href='https://registry.test/details/{lesson.Id}'>{lesson.Date}</a> {lesson.Mode}</td><td>1 {lesson.Topic}</td><td><a href='https://registry.test/edit/{lesson.Id}'>edit</a></td></tr>"));
                var headers = string.Join("", Lessons.Select(lesson => $"<th>{lesson.ShortDate}, {lesson.Mode}</th>"));
                var marks = string.Join("", Lessons.Select(lesson => $"<td>{lesson.Mark}</td>"));
                return await new HtmlParser().ParseDocumentAsync(
                    $"<div><a href='https://registry.test/add'>Adaugare</a></div><table><tr><th>lesson</th></tr>{rows}</table><table><tr><th>NN</th><th>Name</th><th>Spec</th>{headers}</tr><tr><td>1</td><td>Synthetic Student</td><td>spec</td>{marks}</tr></table>");
            }

            if (UseSyntheticRoster && uri.AbsolutePath == "/add")
            {
                return await new HtmlParser().ParseDocumentAsync(
                    $"<form><input id='LessonDate'><select id='LessonMode'><option value='laborator'>Lab</option><option value='curs'>Curs</option></select><textarea id='LessonTopic'></textarea><table><tr><th>NN</th><th>Name</th><th>Spec</th><th>frecvența/nota</th></tr><tr><td>1</td><td>Synthetic Alpha</td><td>spec</td><td><input name='alpha' value='{OtherAudienceMark}'></td></tr><tr><td>2</td><td>Synthetic Beta</td><td>spec</td><td><input name='beta'></td></tr></table></form>");
            }

            if (uri.AbsolutePath.StartsWith("/details/", StringComparison.Ordinal))
            {
                return await new HtmlParser().ParseDocumentAsync($"<input name='id' value='{uri.Segments[^1]}'>");
            }

            return await new HtmlParser().ParseDocumentAsync(
                uri == group.Uri || additionalGroups.Any(item => item.Uri == uri)
                    ? "<div><a href='https://registry.test/add'>Adaugare</a></div><table><tr><th>lesson</th></tr></table>"
                    : "<html></html>");
        }

        public Task SubmitLesson(IDocument document)
        {
            if (!UseSyntheticRoster)
            {
                throw new InvalidOperationException("Unexpected submission.");
            }

            if (document.QuerySelector("input[name^=student-]") is not null)
            {
                SubmittedMarks.Add(
                    document.QuerySelectorAll<IHtmlInputElement>("input[name^=student-]")
                        .Select(input => input.Value)
                        .ToArray());
                return Task.CompletedTask;
            }
            SubmittedMarks.Add(
            [
                document.QuerySelector<IHtmlInputElement>("input[name=alpha]")!.Value,
                document.QuerySelector<IHtmlInputElement>("input[name=beta]")!.Value,
            ]);
            return Task.CompletedTask;
        }

        public Task SubmitDelete(IDocument document)
        {
            if (!AllowDeletes)
            {
                throw new InvalidOperationException("Unexpected deletion.");
            }

            DeleteCalls++;
            if (FailDelete)
            {
                throw new IOException("Synthetic uncertain deletion.");
            }

            var inputValue = document.QuerySelector("input")!
                .GetAttribute("value")!;
            var id = int.Parse(
                inputValue,
                System.Globalization.CultureInfo.InvariantCulture);
            if (id == RefusedLessonId)
            {
                if (UncertainRefusalResponse)
                {
                    throw new IOException("Synthetic unconfirmed response.");
                }

                return Task.CompletedTask;
            }
            Lessons.RemoveAll(lesson => lesson.Id == id);
            if (UncertainSuccessfulResponse)
            {
                throw new IOException("Synthetic unconfirmed successful deletion.");
            }

            return Task.CompletedTask;
        }
    }
}
