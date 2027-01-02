using FmiScheduleUpdates;
using FmiWebsiteInterop;

public sealed class FmiUpdateTests : IDisposable
{
    private readonly TestTempDirectory _temp = new("schedule-update-tests");
    private string _directory => _temp.Path;
    private string State => Path.Combine(_directory, "hashes.json");

    [Fact]
    public async Task FirstRunImportsUnchangedSkipsAndChangedReimportsWholeSnapshot()
    {
        var downloads = Downloads();
        var updater = Create(() => downloads);
        var calls = 0;

        Task Consume(ScheduleUpdate update, CancellationToken token)
        {
            calls++;
            Assert.Equal(expected: 3, actual: update.Downloads.Count);
            var expected2 = new DateOnly(
                year: 2026,
                month: 9,
                day: 25);
            var actual2 = update.PeriodStart;
            Assert.Equal(expected: expected2, actual: actual2);
            return Task.CompletedTask;
        }

        Assert.True((await updater.RunAsync(State, Consume)).Updated);
        var checkpoint = await File.ReadAllTextAsync(State);
        Assert.False((await updater.RunAsync(State, Consume)).Updated);
        Assert.Equal(expected: checkpoint, actual: await File.ReadAllTextAsync(State));
        downloads[1] = downloads[1] with
        {
            Content = "changed bytes"u8.ToArray(),
        };
        Assert.True((await updater.RunAsync(State, Consume)).Updated);
        Assert.Equal(expected: 2, actual: calls);
    }

    [Fact]
    public async Task FailedConsumerLeavesHashesUnchangedAndRetries()
    {
        var downloads = Downloads();
        var updater = Create(() => downloads);
        await updater.RunAsync(State, (_, _) => Task.CompletedTask);
        var checkpoint = await File.ReadAllTextAsync(State);
        downloads[0] = downloads[0] with
        {
            Content = [42],
        };
        await Assert.ThrowsAsync<IOException>(() =>
        {
            var update = updater.RunAsync(State, (_, _) => throw new IOException("generation failed"));
            return update;
        });
        Assert.Equal(expected: checkpoint, actual: await File.ReadAllTextAsync(State));
        Assert.True((await updater.RunAsync(State, (_, _) => Task.CompletedTask)).Updated);
    }

    [Fact]
    public async Task FirstFailureAndIncompleteDownloadDoNotCreateCheckpoint()
    {
        await Assert.ThrowsAsync<FormatException>(() =>
        {
            var update = Create(() => Downloads())
                .RunAsync(State, (_, _) => throw new FormatException("bad PDF"));
            return update;
        });
        bool condition = File.Exists(State);
        Assert.False(condition);
        await Assert.ThrowsAsync<FormatException>(() =>
        {
            var update = Create(() => Downloads()[..2])
                .RunAsync(State, (_, _) => Task.CompletedTask);
            return update;
        });
        bool condition2 = File.Exists(State);
        Assert.False(condition2);
    }

    [Fact]
    public async Task UsesLatestChangedUploadDateAndTodayForMissingDates()
    {
        var downloads = Downloads(new(
            year: 2026,
            month: 9,
            day: 17));
        var updater = Create(() => downloads);

        Assert.Equal(
            expected: new DateOnly(
                year: 2026,
                month: 9,
                day: 17),
            actual: (await updater.RunAsync(State, (_, _) => Task.CompletedTask)).PeriodStart);
        downloads[0] = downloads[0] with
        {
            Content = [42],
            Link = downloads[0].Link with
            {
                UploadDate = new(
                    year: 2026,
                    month: 9,
                    day: 23),
            },
        };

        Assert.Equal(
            expected: new DateOnly(
                year: 2026,
                month: 9,
                day: 23),
            actual: (await updater.RunAsync(State, (_, _) => Task.CompletedTask)).PeriodStart);
        downloads[1] = downloads[1] with
        {
            Content = [43],
            Link = downloads[1].Link with
            {
                UploadDate = null,
            },
        };

        Assert.Equal(
            expected: new DateOnly(
                year: 2026,
                month: 9,
                day: 25),
            actual: (await updater.RunAsync(State, (_, _) => Task.CompletedTask)).PeriodStart);
    }

    [Fact]
    public async Task CancellationDoesNotCommitHashes()
    {
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
        {
            var update = Create(() => Downloads())
                .RunAsync(
                    State,
                    (_, _) =>
                    {
                        cancellation.Cancel();
                        return Task.CompletedTask;
                    },
                    cancellation.Token);
            return update;
        });
        bool condition = File.Exists(State);
        Assert.False(condition);
    }

    [Fact]
    public async Task InvalidCheckpointDoesNotCallConsumer()
    {
        Directory.CreateDirectory(_directory);
        const string invalid = "{\"Version\":1,\"PeriodStart\":\"2026-09-17\",\"Sources\":[]}";
        await File.WriteAllTextAsync(path: State, contents: invalid);
        await Assert.ThrowsAsync<FormatException>(() =>
        {
            var update = Create(() => Downloads())
                .RunAsync(
                    State,
                    (_, _) => throw new Exception("Consumer must not be called"));
            return update;
        });
        Assert.Equal(expected: invalid, actual: await File.ReadAllTextAsync(State));
    }

    [Fact]
    public async Task FutureUploadDateDoesNotCreateCheckpoint()
    {
        await Assert.ThrowsAsync<FutureScheduleUploadDateException>(() =>
        {
            var update = Create(() => Downloads(new(
                    year: 2026,
                    month: 9,
                    day: 26)))
                .RunAsync(
                    State,
                    (_, _) => throw new Exception("Consumer must not be called"));
            return update;
        });
        bool condition = File.Exists(State);
        Assert.False(condition);
    }

    [Fact]
    public void DiscoversRelativeLinksAndExplicitUploadDatesButNotSemesterDates()
    {
        var links = FmiScheduleClient.Discover(
            """
            <p>Anul I Licenţă: <a href="/one.pdf" data-upload-date="2026-09-17">01.09.2026 - 14.12.2026</a></p>
            <p>Anul II Licență: <a href="/two.pdf"><time datetime="2026-09-18T10:00:00">upload</time></a></p>
            <p>Anul III Licenţă: <a href="/three.pdf">01.09.2026 - 14.12.2026</a></p>
            Examene: <a href="/exams.pdf">exams</a>
            """,
            FmiScheduleClient.SchedulePage);
        Assert.Equal(expected: 3, actual: links.Count);
        var expected2 = new Uri("https://fmi.usm.md/one.pdf");
        var actual2 = links[0].Url;
        Assert.Equal(expected: expected2, actual: actual2);
        var expected3 = new DateOnly(
            year: 2026,
            month: 9,
            day: 17);
        DateOnly? expected4 = expected3;
        var actual3 = links[0].UploadDate;
        Assert.Equal(expected: expected4, actual: actual3);
        var expected5 = new DateOnly(
            year: 2026,
            month: 9,
            day: 18);
        DateOnly? expected6 = expected5;
        var actual4 = links[1].UploadDate;
        Assert.Equal(expected: expected6, actual: actual4);
        Assert.Null(links[2].UploadDate);
    }

    [Fact]
    public void ReadsTeachingDatesFromTheLinkText()
    {
        var links = FmiScheduleClient.Discover(
            """
            <p>Anul I Licenţă: <a href="/one.pdf"><strong>01.09.2026 &#8211; 14.12.2026</strong></a></p>
            <p>Anul II Licență: <a href="/two.pdf">14.12.2026 - 01.09.2026</a></p>
            <p>Anul III Licenţă: <a href="/three.pdf">01.02.2027 - 01.05.2027</a></p>
            """,
            FmiScheduleClient.SchedulePage);

        var fall = new FmiTeachingDates(
            Start: new(
                year: 2026,
                month: 9,
                day: 1),
            EndInclusive: new(
                year: 2026,
                month: 12,
                day: 14));
        var spring = new FmiTeachingDates(
            Start: new(
                year: 2027,
                month: 2,
                day: 1),
            EndInclusive: new(
                year: 2027,
                month: 5,
                day: 1));
        FmiTeachingDates?[] expected = [fall, null, spring];
        Assert.Equal(expected: expected, actual: links.Select(link => link.TeachingDates));
    }

    [Fact]
    public void RejectsAmbiguousOrMissingSchedules()
    {
        Assert.Throws<FormatException>(() =>
            FmiScheduleClient.Discover("Anul I Licenţă: <a href='/one.pdf'>one</a>", FmiScheduleClient.SchedulePage));
        Assert.Throws<AmbiguousFmiScheduleLinksException>(() =>
            FmiScheduleClient.Discover(
                "Anul I Licenţă: <a href='/one.pdf'>one</a> Anul I Licenţă: <a href='/two.pdf'>two</a>",
                FmiScheduleClient.SchedulePage));
    }

    private static FmiScheduleUpdater Create(Func<FmiScheduleDownload[]> get) =>
        new(_ => Task.FromResult<IReadOnlyList<FmiScheduleDownload>>(get()), new FixedClock());

    private static FmiScheduleDownload[] Downloads(DateOnly? date = null)
    {
        return Enumerable.Range(start: 1, count: 3)
            .Select(year =>
            {
                int year2 = year;
                string uriString = $"https://fmi.usm.md/orar{year}.pdf";
                var url = new Uri(uriString);
                var uploadDate = date;
                FmiScheduleLink link = new(
                    year2,
                    url,
                    uploadDate);
                byte[] content = [(byte) year];
                var fmiScheduleDownload =
                    new FmiScheduleDownload(link, content);
                return fmiScheduleDownload;
            })
            .ToArray();
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            return new(
                year: 2026,
                month: 9,
                day: 25,
                hour: 12,
                minute: 0,
                second: 0,
                TimeSpan.Zero);
        }

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    public void Dispose()
    {
        _temp.Dispose();
    }
}
