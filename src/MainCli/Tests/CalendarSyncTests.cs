using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;
using ScheduleLib.Cli;
using Event = Google.Apis.Calendar.v3.Data.Event;

public sealed class CalendarSyncTests
{
    private static string? ExpectedCalendarTimestamp(DateTimeOffset? value) =>
        value?.ToString("o", CultureInfo.InvariantCulture);

    [Fact]
    public async Task HumanFormattingFailurePreservesCompletedMutationAndStopsApply()
    {
        using var provider = new Fake();
        using var run = new CliRun();
        using var context = run.CreateContext(
            "calendar sync",
            new(),
            default);
        var failure = await Assert.ThrowsAsync<CalendarStreamingException>(() =>
        {
            return CalendarSync.Run(
                provider,
                "Lessons",
                [new()],
                true,
                default,
                onOutcome: report =>
                {
                    if (report.Id == "0" && report.Status.ToWire() == "completed")
                    {
                        context.StreamUpdate(report with
                        {
                            Human = new ThrowingMessage(),
                        });
                    }
                });
        });
        Assert.Equal(expected: ["delete old"], actual: provider.Writes);
        Assert.Equal(expected: 6, actual: failure.PartialResult.ExitCode);
        string expected2 = "completed";
        var single = Assert.Single(failure.PartialResult.Outcomes);
        string actual2 = single.State.ToWire();
        Assert.Equal(expected: expected2, actual: actual2);
        Assert.IsType<InvalidOperationException>(failure.InnerException!.InnerException);
    }

    private readonly record struct ThrowingMessage : ICliMessage
    {
        public string Format(IFormatProvider provider) =>
            throw new InvalidOperationException("synthetic formatting failure");
    }

    [Theory]
    [InlineData("en-US", false)]
    [InlineData("ro-RO", false)]
    [InlineData("ro-RO", true)]
    public async Task ReportsKeepStructuredSelectionSnapshotsAndOriginalText(string cultureName, bool missingDates)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            using var provider = new Fake();

            DateTimeOffset? start = missingDates
                ? null
                : new(
                    year: 2026,
                    month: 10,
                    day: 18,
                    hour: 9,
                    minute: 0,
                    second: 0,
                    TimeSpan.FromHours(3));
            var end = start?.AddMinutes(90);
            var recurrence = new List<string>
            {
                "RRULE:FREQ=WEEKLY;COUNT=2",
                "EXDATE:20261025T060000Z",
            };
            var desired = new Event
            {
                Summary = "Desired / Știință",
                Start = new()
                {
                    DateTimeDateTimeOffset = start,
                },
                End = new()
                {
                    DateTimeDateTimeOffset = end,
                },
                Recurrence = missingDates ? null : recurrence,
            };
            var expected =
                $"Create event [0]: {desired.Summary}; {start}–{end}; {string.Join(", ", desired.Recurrence ?? [])}";
            var reports = new List<CalendarReport>();
            JsonElement item = default;
            var result = await CalendarSync.Run(
                provider,
                "Lessons",
                [desired],
                false,
                default,
                onOutcome: report =>
                {
                    reports.Add(report);
                    if (report.Id != "desired-0")
                    {
                        return;
                    }
                    item = JsonSerializer.SerializeToElement(report.Item);
                    // A callback can retain the message and mutate the SDK payload.
                    // Only human presentation data is snapshotted; apply still owns the original payload.
                    desired.Summary = "Changed";
                    desired.Start.DateTimeDateTimeOffset = start?.AddDays(1);
                    desired.End.DateTimeDateTimeOffset = end?.AddDays(1);
                    recurrence.Clear();
                });

            var message = Assert.IsType<CalendarDesiredEventMessage>(reports.Single(x => x.Id == "desired-0").Human);
            Assert.Equal(expected: 0, actual: message.Index);
            Assert.Equal(expected: "Desired / Știință", actual: message.Summary);
            Assert.Equal(expected: start, actual: message.Start);
            Assert.Equal(expected: end, actual: message.End);
            string[] expected2;
            if (missingDates)
            {
                expected2 = [];
            }
            else
            {
                expected2 = new[]
                {
                    "RRULE:FREQ=WEEKLY;COUNT=2",
                    "EXDATE:20261025T060000Z",
                };
            }

            IEnumerable<string> expected3 = expected2;
            IEnumerable<string> actual4 = message.Recurrence;
            Assert.Equal(expected: expected3, actual: actual4);

            Assert.Equal(expected: expected, actual: message.Format(CultureInfo.CurrentCulture));
            var deleted = Assert.IsType<CalendarDeletedEventMessage>(reports.Single(x => x.Id == "deleted-0").Human);
            Assert.Equal(expected: "old-event", actual: deleted.Id);
            Assert.Equal(expected: "Old", actual: deleted.Summary);

            Assert.Equal(expected: "Delete event old-event: Old", actual: deleted.Format(CultureInfo.CurrentCulture));
            Assert.Equal(
                expected: ["0", "1", "2"],
                actual: reports.Where(x => x.Status.ToWire() == "planned")
                    .Select(x => x.Id));
            string expected4 = "create event: planned; calendar ; event ; desired index 0";
            string actual5 = reports.Single(x => x.Id == "2").Human
                .Format(CultureInfo.CurrentCulture);
            Assert.Equal(
                expected: expected4,
                actual: actual5);
            Assert.Equal(
                expected: ["index", "summary", "start", "end", "recurrence"],
                actual: item.EnumerateObject()
                    .Select(x => x.Name));
            string? expectedStartTimestamp = ExpectedCalendarTimestamp(start);
            Assert.Equal(
                expected: expectedStartTimestamp,
                actual: item.GetProperty("start")
                    .GetString());
            string? expectedEndTimestamp = ExpectedCalendarTimestamp(end);
            Assert.Equal(
                expected: expectedEndTimestamp,
                actual: item.GetProperty("end")
                    .GetString());

            JsonValueKind expectedDateKind = missingDates ? JsonValueKind.Null : JsonValueKind.Array;

            var recurrenceKind = item.GetProperty("recurrence").ValueKind;
            Assert.Equal(
                expected: expectedDateKind,
                actual: recurrenceKind);
            object expected5 = desired;
            var actual6 = Assert.Single(result.DesiredEvents);
            object actual7 = actual6;
            Assert.Same(expected: expected5, actual: actual7);
            Assert.Equal(expected: "Changed", actual: desired.Summary);
            Assert.Empty(provider.Writes);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public async Task PreviewReportsReplacementAndEventsWithoutWrites()
    {
        using var provider = new Fake();
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [
                new()
                {
                    Summary = "Desired",
                },
            ],
            false,
            default);
        Assert.Equal(expected: "actual@example.test", actual: result.Account);
        Assert.Equal(expected: "old", actual: result.ReplacedCalendar!.Id);
        string expected2 = "old-event";
        var single = Assert.Single(result.DeletedEvents);
        string actual2 = single.Id;
        Assert.Equal(expected: expected2, actual: actual2);
        string expected3 = "Desired";
        var single2 = Assert.Single(result.DesiredEvents);
        string actual3 = single2.Summary;
        Assert.Equal(expected: expected3, actual: actual3);
        Assert.Empty(provider.Writes);
        Assert.Empty(result.Outcomes);
    }

    [Fact]
    public async Task ApplyRecomputesRemoteStateAndReportsNewIds()
    {
        using var provider = new Fake();
        await CalendarSync.Run(
            provider,
            "Lessons",
            [],
            false,
            default);
        provider.Destination = "changed";
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [new()],
            true,
            default);
        Assert.Equal(
            expected: new[]
            {
                "delete changed",
                "calendar",
                "event new",
            },
            actual: provider.Writes);
        Assert.Equal(expected: "new", actual: result.CreatedCalendarId);
        Assert.Equal(expected: "event-1", actual: result.Outcomes.Last().EventId);
        Assert.Equal(expected: 0, actual: result.ExitCode);
    }

    [Theory]
    [InlineData("calendar", 2)]
    [InlineData("event", 3)]
    public async Task UncertainCreatesAreNotRetriedAndPreserveCompletedOutcomes(string fail, int writes)
    {
        using var provider = new Fake
        {
            Fail = fail,
        };
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [new(), new()],
            true,
            default);
        Assert.Equal(expected: 6, actual: result.ExitCode);
        Assert.Equal(expected: writes, actual: provider.Writes.Count);
        Assert.Equal(
            expected: "uncertain",
            actual: result.Outcomes.Last().State
                .ToWire());
        Assert.Equal(
            expected: "completed",
            actual: result.Outcomes.First().State
                .ToWire());
        string? expected2;
        if (fail == "calendar")
        {
            expected2 = null;
        }
        else
        {
            expected2 = "new";
        }

        string? actual2 = result.CreatedCalendarId;
        Assert.Equal(expected: expected2, actual: actual2);
    }

    [Theory]
    [InlineData("token-invalid_grant", CliExit.AuthenticationRequired)]
    [InlineData("token-access_denied", CliExit.AuthenticationRequired)]
    [InlineData("token-temporarily_unavailable", CliExit.IoFailure)]
    [InlineData("token-server_error", CliExit.IoFailure)]
    public async Task TokenProviderResponsesRequireLoginOnlyWhenTheGrantIsRejected(string fail, int exit)
    {
        using var provider = new Fake
        {
            Fail = fail,
            Missing = true,
        };
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [new()],
            true,
            default);
        Assert.Equal(expected: exit, actual: result.ExitCode);
        Assert.Equal(expected: "failed", actual: result.Outcomes[0].State.ToWire());
        Assert.All(
            result.Outcomes.Skip(1),
            x => Assert.Equal(expected: "not-attempted", actual: x.State.ToWire()));
        var errors = string.Join('\n', result.Errors);
        Assert.DoesNotContain(expectedSubstring: "synthetic-private-detail", actualString: errors);
        if (exit == CliExit.IoFailure)
        {
            Assert.Equal(
                expected: RemoteSyncOutcomes.CredentialRefreshTransportError,
                actual: Assert.Single(result.Errors));
        }
    }

    [Fact]
    public async Task RejectedFirstCreateIsFailureBeforePartialApplication()
    {
        using var provider = new Fake
        {
            Fail = "rejected",
            Missing = true,
        };
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [new()],
            true,
            default);
        Assert.Equal(expected: 5, actual: result.ExitCode);
        string expected2 = "failed";
        var single = Assert.Single(result.Outcomes);
        string actual3 = single.State.ToWire();
        Assert.Equal(expected: expected2, actual: actual3);

        Assert.Equal(expected: "calendar", actual: Assert.Single(provider.Writes));
    }

    [Fact]
    public async Task CancellationAfterOneEventKeepsItsIdAndIdentifiesTheNextUncertainEvent()
    {
        using var cancel = new CancellationTokenSource();
        using var provider = new Fake
        {
            Fail = "cancel-second",
            Cancellation = cancel,
        };
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [new(), new()],
            true,
            cancel.Token);
        Assert.Equal(expected: 130, actual: result.ExitCode);
        Assert.Equal(expected: "event-1", actual: result.Outcomes[2].EventId);
        Assert.Equal(expected: 0, actual: result.Outcomes[2].DesiredEventIndex);
        Assert.Equal(expected: 1, actual: result.Outcomes[3].DesiredEventIndex);
        Assert.Equal(expected: "uncertain", actual: result.Outcomes[3].State.ToWire());
    }

    [Fact]
    public async Task CancellationDuringCreatePreservesCalendarAndUncertainEvent()
    {
        using var cancel = new CancellationTokenSource();
        using var provider = new Fake
        {
            Fail = "cancel",
            Cancellation = cancel,
        };
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [new(), new()],
            true,
            cancel.Token);
        Assert.Equal(expected: 130, actual: result.ExitCode);
        Assert.Equal(expected: "new", actual: result.CreatedCalendarId);
        Assert.Equal(expected: 3, actual: result.Outcomes.Count);
        Assert.Equal(
            expected: "uncertain",
            actual: result.Outcomes.Last().State
                .ToWire());
        Assert.Equal(expected: 3, actual: provider.Writes.Count);
    }

    [Fact]
    public async Task CancellationAfterAnAttemptRecordsUncertainAndReportsTheRestAsNotAttempted()
    {
        using var cancel = new CancellationTokenSource();
        using var provider = new Fake
        {
            Fail = "cancel",
            Cancellation = cancel,
        };
        var reports = new List<CalendarReport>();
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [new(), new()],
            true,
            cancel.Token,
            onOutcome: reports.Add);
        Assert.Equal(expected: CliExit.Cancelled, actual: result.ExitCode);
        Assert.Equal(expected: ActionState.Uncertain, actual: result.Outcomes.Last().State);
        var lastEventReports = reports.Where(x => x.Id == "3").Select(x => x.Status);
        Assert.Equal(expected: [ActionState.Planned, ActionState.NotAttempted], actual: lastEventReports);
    }

    [Fact]
    public async Task UnexpectedFailureAfterAnAttemptRecordsUncertainAndReportsTheRestAsNotAttempted()
    {
        using var provider = new Fake
        {
            Fail = "calendar",
        };
        var reports = new List<CalendarReport>();
        var result = await CalendarSync.Run(
            provider,
            "Lessons",
            [new()],
            true,
            default,
            onOutcome: reports.Add);
        Assert.Equal(expected: CliExit.Partial, actual: result.ExitCode);
        Assert.Equal(
            expected: [ActionState.Completed, ActionState.Uncertain],
            actual: result.Outcomes.Select(x => x.State));
        var eventReports = reports.Where(x => x.Id == "2").Select(x => x.Status);
        Assert.Equal(expected: [ActionState.Planned, ActionState.NotAttempted], actual: eventReports);
    }

    [Fact]
    public async Task ActualAccountAndDestinationLockBlocksAliasesBeforeRemoteStateRead()
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var root = temp.Path;
        try
        {
            await using var lease = await LocalFileLock.Acquire(
                CalendarSync.LockPath(
                    root: root,
                    account: "actual@example.test",
                    name: "Lessons"),
                default);
            using var provider = new Fake();
            await Assert.ThrowsAsync<LocalOperationBusyException>(() => CalendarSync.Run(
                provider,
                name: "Lessons",
                [],
                true,
                default,
                lockRoot: root));
            Assert.Equal(expected: 0, actual: provider.ListCalls);
            Assert.Empty(provider.Writes);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("primary", false)]
    [InlineData("Lessons", true)]
    public async Task PrimaryNameAndActualPrimaryDestinationAreProhibited(string name, bool primary)
    {
        using var provider = new Fake
        {
            Primary = primary,
        };
        await Assert.ThrowsAsync<ArgumentException>(() => CalendarSync.Run(
            provider,
            name,
            [],
            true,
            default));
        Assert.Empty(provider.Writes);
    }

    [Theory]
    [InlineData(
        new[]
        {
            "calendar",
            "sync",
            "--help",
        },
        0)]
    [InlineData(
        new[]
        {
            "calendar",
            "sync",
            "--output",
            "x",
        },
        2)]
    public async Task HelpAndIrrelevantOptionsDoNotLoadSchedule(string[] args, int exit)
        => Assert.Equal(expected: exit, actual: await CliHost.Run(args));

    [Fact]
    public async Task MissingProfileIsCleanJsonConfigurationFailure()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            Assert.Equal(
                expected: 3,
                actual: await new CalendarFixture(null).Sync(
                    new(),
                    new(),
                    new()
                    {
                        Json = true,
                    },
                    new()));
            using var document = JsonDocument.Parse(output.ToString());
            Assert.Equal(
                expected: "calendar sync",
                actual: document.RootElement.GetProperty("command")
                    .GetString());
            Assert.Equal(
                expected: 3,
                actual: document.RootElement.GetProperty("exitCode")
                    .GetInt32());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task TeacherOutsideTheScheduleIsNamedInTheErrors()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        using var fake = new Fake();
        try
        {
            Console.SetOut(output);
            var exit = await new CalendarFixture(fake).Sync(
                CliTestHost.FixtureSource,
                new()
                {
                    Profile = TestProfiles.Owner,
                },
                new()
                {
                    Json = true,
                },
                new());

            Assert.Equal(expected: CliExit.InvalidConfiguration, actual: exit);
            using var document = JsonDocument.Parse(output.ToString());
            var error = Assert.Single(
                document.RootElement.GetProperty("errors")
                    .EnumerateArray());
            Assert.Equal(
                expected: $"Selected teacher '{TestProfiles.Owner}' is absent from this schedule.",
                actual: error.GetString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task CommandBuildsRealRecurringPayloadAndOutputsOneJsonPreview()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        using var fake = new Fake();
        try
        {
            Console.SetOut(output);
            var command = new CalendarFixture(fake);
            Assert.Equal(
                expected: 0,
                actual: await command.Sync(
                    new()
                    {
                        NoCache = true,
                        DataDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures"),
                    },
                    new()
                    {
                        Profile = TestProfiles.OtherTeacher,
                    },
                    new()
                    {
                        Json = true,
                    },
                    new()));
            using var document = JsonDocument.Parse(output.ToString());
            var data = document.RootElement.GetProperty("data");
            Assert.Equal(
                expected: "preview",
                actual: document.RootElement.GetProperty("status")
                    .GetString());
            Assert.NotEmpty(data.GetProperty("desiredEvents")
                .EnumerateArray());
            var desiredCount = data.GetProperty("desiredEvents")
                .GetArrayLength();
            var calendarName = data.GetProperty("calendarName")
                .GetString();
            Assert.Equal(
                expected: new[]
                {
                    $"Create calendar {calendarName} with a new ID",
                    $"Create {desiredCount} events with new IDs",
                },
                actual: document.RootElement.GetProperty("actions")
                    .EnumerateArray()
                    .Select(x => x.GetString()));
            Assert.Empty(fake.Writes);
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public async Task FailureToEndServicesKeepsTheAppliedResult()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        using var fake = new Fake();
        try
        {
            Console.SetOut(output);
            var command = new CalendarFixture(
                fake,
                services => services.AddScoped<IGoogleConnector<BuiltGoogleCalendarConfig, ICalendarSyncProvider>>(_ =>
                    new ConnectorFailingToEnd(fake)));
            var exit = await command.Sync(
                new()
                {
                    NoCache = true,
                    DataDirectory = CliTestHost.FixturesDirectory,
                },
                new()
                {
                    Profile = TestProfiles.OtherTeacher,
                },
                new()
                {
                    Json = true,
                },
                new()
                {
                    Apply = true,
                });

            Assert.Equal(expected: CliExit.Unexpected, actual: exit);
            using var document = JsonDocument.Parse(output.ToString());
            var result = document.RootElement;
            Assert.StartsWith(
                expectedStartString: "Ending the command's services failed: ",
                actualString: result.GetProperty("errors")[0]
                    .GetString());
            Assert.NotEmpty(result.GetProperty("data")
                .GetProperty("outcomes")
                .EnumerateArray());
            Assert.NotEmpty(fake.Writes);
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private sealed class ConnectorFailingToEnd(ICalendarSyncProvider provider)
        : IGoogleConnector<BuiltGoogleCalendarConfig, ICalendarSyncProvider>, IDisposable
    {
        public Task<ICalendarSyncProvider> Connect(BuiltGoogleCalendarConfig config, CancellationToken token) =>
            Task.FromResult(provider);

        public void Dispose() => throw new InvalidOperationException("The connector did not end.");
    }

    private sealed class Fake : ICalendarSyncProvider
    {
        public List<string> Writes { get; } = [];

        public string Destination { get; set; } = "old";

        public string? Fail { get; init; }

        public CancellationTokenSource? Cancellation { get; init; }

        public bool Primary { get; init; }

        public bool Missing { get; init; }

        private int _events;

        public int ListCalls { get; private set; }

        public Task<string> GetAccount(CancellationToken token) => Task.FromResult("actual@example.test");

        public Task<IReadOnlyList<CalendarDestination>> ListCalendars(CancellationToken token)
        {
            ListCalls++;
            return Task.FromResult<IReadOnlyList<CalendarDestination>>(
                Missing
                    ? []
                    :
                    [
                        new(
                            Id: Destination,
                            Summary: "Lessons",
                            Primary),
                    ]);
        }

        public Task<IReadOnlyList<CalendarEventIdentity>> ListEvents(string id, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<CalendarEventIdentity>>([new(Id: "old-event", Summary: "Old")]);

        public Task DeleteCalendar(string id, CancellationToken token)
        {
            Writes.Add($"delete {id}");
            return Task.CompletedTask;
        }

        public Task<string> CreateCalendar(string summary, CancellationToken token)
        {
            Writes.Add("calendar");
            if (Fail == "rejected")
            {
                throw new Google.GoogleApiException(serviceName: "calendar", message: "Rejected")
                {
                    HttpStatusCode = System.Net.HttpStatusCode.BadRequest,
                };
            }

            if (Fail == "calendar")
            {
                throw new IOException("Response lost after creating calendar");
            }

            if (Fail?.StartsWith("token-", StringComparison.Ordinal) == true)
            {
                throw new Google.Apis.Auth.OAuth2.Responses.TokenResponseException(
                    new Google.Apis.Auth.OAuth2.Responses.TokenErrorResponse
                    {
                        Error = Fail["token-".Length..],
                        ErrorDescription = "synthetic-private-detail",
                    });
            }

            return Task.FromResult("new");
        }

        public Task<string> CreateEvent(
            string id,
            Event ev,
            CancellationToken token)
        {
            Writes.Add($"event {id}");
            _events++;

            if (!(Fail != "cancel-second") && (_events == 2))
            {
                Cancellation!.Cancel();
                throw new OperationCanceledException(token);
            }
            if (Fail == "event")
            {
                throw new IOException("Response lost after creating event");
            }

            if (Fail == "cancel")
            {
                Cancellation!.Cancel();
                throw new OperationCanceledException(token);
            }
            return Task.FromResult("event-1");
        }

        public void Dispose()
        {
        }
    }
}
