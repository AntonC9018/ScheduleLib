using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScheduleLib;
using ScheduleService.Api;
using ScheduleService.Calendars;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Tests;

/// <summary>The service from the website's files to its HTTP answers.</summary>
public sealed class ServiceTests : IDisposable
{
    private readonly TestTempDirectory _data = new("schedule-service");

    public void Dispose()
    {
        _data.Dispose();
    }

    private async Task<RunningService> StartAsync(Action<Dictionary<string, string?>>? configure = null)
    {
        return await RunningService.StartAsync(_data.Path, configure);
    }

    [Fact]
    public async Task ServesTheTimetableOfTheWebsite()
    {
        await using var service = await StartAsync();

        var status = await service.GetAsync<StatusAnswer>("/api/v1/status");
        var groups = await service.GetAsync<TimetableGroup[]>("/api/v1/groups");
        var group = await service.GetAsync<TimetableGroup>("/api/v1/groups/ia2401");
        var teachers = await service.GetAsync<string[]>("/api/v1/teachers");
        var week = await service.GetAsync<LessonsAnswer>("/api/v1/lessons");

        Assert.Equal(expected: ImportedFixture.Term, actual: status.Term);
        Assert.Equal(expected: service.Time.GetUtcNow(), actual: status.LastSucceededAt);
        Assert.Empty(status.GroupsWithoutTeachingDates);
        Assert.Equal(expected: groups.Length, actual: status.GroupCount);
        Assert.Equal(expected: teachers.Length, actual: status.TeacherCount);
        Assert.Equal(expected: week.Lessons.Length, actual: status.LessonCount);
        Assert.Equal(expected: ImportedFixture.FirstProjection.Lessons.Length, actual: week.Lessons.Length);
        Assert.Equal(expected: "IA2401", actual: group.Name);
        Assert.Contains(group.Choices, choice => choice.Options.Contains("Securitatea rețelelor"));
    }

    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/style.css", "text/css")]
    [InlineData("/app.js", "text/javascript")]
    [InlineData("/state.js", "text/javascript")]
    [InlineData("/lessons.js", "text/javascript")]
    [InlineData("/subscription.js", "text/javascript")]
    public async Task ServesTheWebPage(string path, string contentType)
    {
        await using var service = await StartAsync();

        using var response = await service.Client.GetAsync(path);

        Assert.Equal(expected: HttpStatusCode.OK, actual: response.StatusCode);
        Assert.Equal(expected: contentType, actual: response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task OptionsLeaveOutTheOtherOptionalSubjects()
    {
        await using var service = await StartAsync();

        var all = await service.GetAsync<LessonsAnswer>("/api/v1/lessons?group=IA2401");
        var chosen = await service.GetAsync<LessonsAnswer>(
            "/api/v1/lessons?group=IA2401&option=dezvoltarea aplicatiilor mobile&option=Securitatea rețelelor");

        var left = all.Lessons.Select(lesson => lesson.Course)
            .Except(chosen.Lessons.Select(lesson => lesson.Course))
            .Order(StringComparer.Ordinal);
        Assert.Equal(
            expected: ["Design audio și efecte vizuale", "Realitate virtuală și augmentată", "Securitatea aplicațiilor web și mobile"],
            actual: left);
        Assert.Contains(chosen.Lessons, lesson => lesson.Course == "Securitatea rețelelor");

        // Nothing was chosen in the third bloc, so both of its subjects stay.
        Assert.Contains(chosen.Lessons, lesson => lesson.Course == "Dezvoltarea de aplicații server-side");
        Assert.Contains(chosen.Lessons, lesson => lesson.Course == "Fotogrametrie și scanare 3D");
    }

    [Fact]
    public async Task TeachersSeeOnlyTheirLessons()
    {
        await using var service = await StartAsync();

        var week = await service.GetAsync<LessonsAnswer>("/api/v1/lessons?teacher=L. Prepelita");
        var shared = await service.GetAsync<LessonsAnswer>("/api/v1/lessons?teacher=L. Prepelita&group=IA2401");

        Assert.NotEmpty(shared.Lessons);
        Assert.True(shared.Lessons.Length < week.Lessons.Length);
        Assert.All(week.Lessons, lesson => Assert.Contains("L. Prepeliță", lesson.Teachers));
        Assert.All(shared.Lessons, lesson =>
        {
            var groups = lesson.Attendance.Select(attendance => attendance.Group);
            Assert.Contains("IA2401", groups);
        });
    }

    [Fact]
    public async Task TheWeekCanBeNarrowedToADayAndAParity()
    {
        await using var service = await StartAsync();

        var tuesdays = await service.GetAsync<LessonsAnswer>("/api/v1/lessons?day=Tuesday&parity=odd");

        Assert.NotEmpty(tuesdays.Lessons);
        Assert.All(tuesdays.Lessons, lesson => Assert.Equal(expected: DayOfWeek.Tuesday, actual: lesson.Day));
        Assert.DoesNotContain(tuesdays.Lessons, lesson => lesson.Parity == Parity.EvenWeek);
        Assert.Contains(tuesdays.Lessons, lesson => lesson.Parity == Parity.OddWeek);
    }

    [Fact]
    public async Task TodayTomorrowAndTuesdayFollowTheClockOfTheFaculty()
    {
        await using var service = await StartAsync();

        var today = await service.GetAsync<DayAnswer>("/api/v1/lessons/today");
        var tuesday = await service.GetAsync<DayAnswer>("/api/v1/lessons/on/tuesday");
        var monday = await service.GetAsync<DayAnswer>("/api/v1/lessons/on/Monday");
        var tomorrow = await service.GetAsync<DayAnswer>("/api/v1/lessons/tomorrow");

        Assert.Equal(expected: new(year: 2026, month: 9, day: 22), actual: today.Date);
        Assert.Equal(expected: DayOfWeek.Tuesday, actual: today.Day);
        Assert.Equal(expected: DayStatus.Teaching, actual: today.Status);
        Assert.Equal(expected: Parity.OddWeek, actual: today.WeekParity);
        Assert.DoesNotContain(today.Lessons, lesson => lesson.Parity == Parity.EvenWeek);
        Assert.Equal(expected: today.Date, actual: tuesday.Date);
        Assert.Equal(expected: today.Lessons.Length, actual: tuesday.Lessons.Length);
        Assert.Equal(expected: new(year: 2026, month: 9, day: 28), actual: monday.Date);
        Assert.Equal(expected: Parity.EvenWeek, actual: monday.WeekParity);
        Assert.Equal(expected: new(year: 2026, month: 9, day: 23), actual: tomorrow.Date);

        // 21:30 UTC is already the next day in Chișinău.
        await service.PassAsync(TimeSpan.FromHours(13));
        var nextDay = await service.GetAsync<DayAnswer>("/api/v1/lessons/today");
        Assert.Equal(expected: tomorrow.Date, actual: nextDay.Date);
    }

    [Fact]
    public async Task NowHasTheLessonsThatHaveStartedAndNotEnded()
    {
        await using var service = await StartAsync();

        // 11:30, when the third slot starts.
        var third = await service.GetAsync<DayAnswer>("/api/v1/lessons/now");
        Assert.NotEmpty(third.Lessons);
        Assert.All(third.Lessons, lesson => Assert.Equal(expected: 3, actual: lesson.Slot));

        await service.PassAsync(TimeSpan.FromMinutes(89));
        var lastMinute = await service.GetAsync<DayAnswer>("/api/v1/lessons/now");
        Assert.Equal(expected: third.Lessons.Length, actual: lastMinute.Lessons.Length);

        await service.PassAsync(TimeSpan.FromMinutes(1));
        var pause = await service.GetAsync<DayAnswer>("/api/v1/lessons/now");
        Assert.Empty(pause.Lessons);
        Assert.Equal(expected: DayStatus.Teaching, actual: pause.Status);

        await service.PassAsync(TimeSpan.FromMinutes(15));
        var fourth = await service.GetAsync<DayAnswer>("/api/v1/lessons/now");
        Assert.NotEmpty(fourth.Lessons);
        Assert.All(fourth.Lessons, lesson => Assert.Equal(expected: 4, actual: lesson.Slot));
    }

    [Theory]
    [InlineData("2026-10-14", DayStatus.Holiday)]
    [InlineData("2026-12-15", DayStatus.OutsideSemester)]
    [InlineData("2026-08-31", DayStatus.OutsideSemester)]
    [InlineData("2027-02-02", DayStatus.OutsideSemester)]
    public async Task DaysWithoutTeachingSayWhy(string date, DayStatus status)
    {
        await using var service = await StartAsync();

        var day = await service.GetAsync<DayAnswer>($"/api/v1/lessons/on/{date}?group=IA2401");

        Assert.Equal(expected: status, actual: day.Status);
        Assert.Empty(day.Lessons);
    }

    [Fact]
    public async Task TheCalendarHasTheLessonsOfEachDate()
    {
        await using var service = await StartAsync();
        const string student = "group=IA2401&option=Dezvoltarea aplicațiilor mobile&option=Securitatea rețelelor";
        int lessonCount = 0;
        var end = new DateOnly(year: 2026, month: 12, day: 31);
        for (var date = new DateOnly(year: 2026, month: 9, day: 1); date < end; date = date.AddDays(1))
        {
            var day = await service.GetAsync<DayAnswer>($"/api/v1/lessons/on/{date:yyyy-MM-dd}?{student}");
            lessonCount += day.Lessons.Length;
        }

        using var response = await service.Client.GetAsync($"/api/v1/calendar.ics?{student}");
        var calendar = await response.Content.ReadAsStringAsync();

        Assert.Equal(expected: "text/calendar", actual: response.Content.Headers.ContentType?.MediaType);
        int eventCount = Regex.Count(input: calendar, pattern: "BEGIN:VEVENT");
        Assert.Equal(expected: lessonCount, actual: eventCount);
        Assert.Contains(expectedSubstring: "X-WR-CALNAME:Orar IA2401 Sem 5", actualString: calendar);
        Assert.Contains(expectedSubstring: "REFRESH-INTERVAL;VALUE=DURATION:PT1H", actualString: calendar);
        Assert.Contains(expectedSubstring: "DTSTART;TZID=Europe/Chisinau:20260901T", actualString: calendar);
        Assert.DoesNotContain(expectedSubstring: "Design audio", actualString: calendar);
        Assert.DoesNotContain(expectedSubstring: ":20261014T", actualString: calendar);
    }

    [Fact]
    public async Task TheCalendarOfATeacherNamesTheGroups()
    {
        await using var service = await StartAsync();

        var calendar = await service.Client.GetStringAsync("/api/v1/calendar.ics?teacher=L. Prepelita");

        Assert.Contains(expectedSubstring: "X-WR-CALNAME:Orar L. Prepeliță", actualString: calendar);
        Assert.Contains(expectedSubstring: "DESCRIPTION:IA2401", actualString: calendar);
    }

    [Theory]
    [InlineData("lessons?group=nobody", HttpStatusCode.NotFound)]
    [InlineData("groups/nobody", HttpStatusCode.NotFound)]
    [InlineData("lessons/today?teacher=nobody", HttpStatusCode.NotFound)]
    [InlineData("lessons?group=IA2401&option=nothing", HttpStatusCode.BadRequest)]
    [InlineData("lessons?option=I", HttpStatusCode.BadRequest)]
    [InlineData("lessons?day=someday", HttpStatusCode.BadRequest)]
    [InlineData("lessons?day=2", HttpStatusCode.BadRequest)]
    [InlineData("lessons?parity=third", HttpStatusCode.BadRequest)]
    [InlineData("lessons/on/2026-02-30", HttpStatusCode.BadRequest)]
    [InlineData("calendar.ics", HttpStatusCode.BadRequest)]
    public async Task WrongQuestionsGetAnExplanation(string question, HttpStatusCode expected)
    {
        await using var service = await StartAsync();

        using var response = await service.Client.GetAsync($"/api/v1/{question}");

        Assert.Equal(expected: expected, actual: response.StatusCode);
        Assert.Equal(expected: "application/problem+json", actual: response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        string? detail = problem.RootElement.GetProperty("detail")
            .GetString();
        Assert.False(string.IsNullOrEmpty(detail));
    }

    [Theory]
    [InlineData("lessons?group=IA2401")]
    [InlineData("calendar.ics?group=IA2401")]
    [InlineData("groups")]
    [InlineData("groups/IA2401")]
    public async Task AnUnchangedAnswerIsNotSentTwice(string question)
    {
        string tag;
        await using (var service = await StartAsync())
        {
            using var first = await service.Client.GetAsync($"/api/v1/{question}");
            tag = Assert.Single(first.Headers.GetValues("ETag"));
        }

        // The answer stays the same over a restart too.
        await using var restarted = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/{question}");
        request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(tag));
        using var second = await restarted.Client.SendAsync(request);

        Assert.Equal(expected: HttpStatusCode.NotModified, actual: second.StatusCode);
        Assert.Empty(await second.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task CompressedAnswersSayTheSame(string encoding)
    {
        const string question = "/api/v1/lessons?group=IA2401";
        await using var service = await StartAsync();
        var plain = await service.Client.GetByteArrayAsync(question);
        using var request = new HttpRequestMessage(HttpMethod.Get, question);
        request.Headers.AcceptEncoding.Add(new(encoding));
        var refused = encoding == "br"
            ? "gzip"
            : "br";
        request.Headers.AcceptEncoding.Add(new(refused, quality: 0));

        using var response = await service.Client.SendAsync(request);

        var compressed = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(expected: encoding, actual: Assert.Single(response.Content.Headers.ContentEncoding));
        Assert.Equal(expected: "Accept-Encoding", actual: Assert.Single(response.Headers.Vary));
        Assert.True(compressed.Length < plain.Length);
        Assert.Equal(expected: plain, actual: Decompress(compressed, encoding));
    }

    [Theory]
    [InlineData("br;q=0.5, gzip", "gzip")]
    [InlineData("gzip, br", "br")]
    [InlineData("identity, br;q=0.5", "")]
    [InlineData("*;q=0", "")]
    public async Task TheClientSaysWhichCompressionItPrefers(string accepted, string expected)
    {
        await using var service = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/lessons?group=IA2401");
        request.Headers.Add(name: "Accept-Encoding", value: accepted);

        using var response = await service.Client.SendAsync(request);

        Assert.Equal(expected: expected, actual: string.Join(' ', response.Content.Headers.ContentEncoding));
    }

    [Fact]
    public async Task TheHeadersOfACalendarCanBeAskedForAlone()
    {
        await using var service = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Head, "/api/v1/calendar.ics?group=IA2401");

        using var response = await service.Client.SendAsync(request);

        Assert.Equal(expected: HttpStatusCode.OK, actual: response.StatusCode);
        Assert.Equal(expected: "text/calendar", actual: response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    private static byte[] Decompress(byte[] content, string encoding)
    {
        using var input = new MemoryStream(content);
        using Stream decompression = encoding == "br"
            ? new BrotliStream(input, CompressionMode.Decompress)
            : new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        decompression.CopyTo(output);
        return output.ToArray();
    }

    [Fact]
    public async Task WithoutATimetableTheServiceIsNotReady()
    {
        var website = new FakeWebsite
        {
            IsDown = true,
        };
        await using var service = new RunningService(_data.Path, website);

        using var live = await service.Client.GetAsync("/health/live");
        await service.WaitForCheckAsync();
        using var ready = await service.Client.GetAsync("/health/ready");
        using var lessons = await service.Client.GetAsync("/api/v1/lessons");

        Assert.Equal(expected: HttpStatusCode.OK, actual: live.StatusCode);
        Assert.Equal(expected: HttpStatusCode.ServiceUnavailable, actual: ready.StatusCode);
        Assert.Equal(expected: HttpStatusCode.ServiceUnavailable, actual: lessons.StatusCode);
        Assert.NotNull(lessons.Headers.RetryAfter);

        website.IsDown = false;
        await service.PassAsync(TimeSpan.FromMinutes(5));
        await service.WaitForCheckAsync();
        using var readyLater = await service.Client.GetAsync("/health/ready");
        Assert.Equal(expected: HttpStatusCode.OK, actual: readyLater.StatusCode);
    }

    [Fact]
    public async Task TheLastTimetableOutlivesTheWebsiteAndARestart()
    {
        string version;
        await using (var service = await StartAsync())
        {
            version = (await service.GetAsync<StatusAnswer>("/api/v1/status")).Version;
            var succeededAt = service.Time.GetUtcNow();
            service.Website.IsDown = true;
            await service.PassAsync(TimeSpan.FromHours(1));
            await service.WaitForCheckAsync();

            var status = await service.GetAsync<StatusAnswer>("/api/v1/status");
            Assert.Equal(expected: version, actual: status.Version);
            Assert.Equal(expected: succeededAt, actual: status.LastSucceededAt);
            Assert.NotEqual(expected: succeededAt, actual: status.LastCheckedAt);
        }

        await using var restarted = new RunningService(
            _data.Path,
            new FakeWebsite
            {
                IsDown = true,
            });
        var restartedStatus = await restarted.GetAsync<StatusAnswer>("/api/v1/status");
        var week = await restarted.GetAsync<LessonsAnswer>("/api/v1/lessons?group=IA2401");
        Assert.Equal(expected: version, actual: restartedStatus.Version);
        Assert.Null(restartedStatus.LastSucceededAt);
        Assert.NotEmpty(week.Lessons);
    }

    [Fact]
    public async Task AnUnreadableTimetableIsReplaced()
    {
        await File.WriteAllTextAsync(path: Path.Combine(_data.Path, "timetable.json"), contents: "{ \"sources\": ");

        await using var service = await StartAsync();

        var lessons = await service.GetAsync<LessonsAnswer>("/api/v1/lessons?group=IA2401");
        Assert.NotEmpty(lessons.Lessons);
    }

    [Fact]
    public async Task LessonsKeepTheirIdsOverAChangeAndARestart()
    {
        string[] first;
        await using (var service = await StartAsync())
        {
            first = await ReadIdsAsync(service);
            service.Website.Version = FakeWebsite.SecondVersion;
            await service.PassAsync(TimeSpan.FromHours(1));
            await service.WaitForCheckAsync();
        }

        await using var restarted = new RunningService(
            _data.Path,
            new FakeWebsite
            {
                Version = FakeWebsite.SecondVersion,
            });
        await restarted.WaitForCheckAsync();
        var second = await ReadIdsAsync(restarted);
        var changes = TimetableDiff.Compare(
            before: ImportedFixture.FirstProjection,
            after: LessonIdentity.Keep(
                before: ImportedFixture.FirstProjection,
                after: ImportedFixture.SecondProjection));

        Assert.Equal(
            expected: changes.Count(change => change.Kind == LessonChangeKind.Added),
            actual: second.Except(first).Count());
        Assert.Equal(
            expected: changes.Count(change => change.Kind == LessonChangeKind.Removed),
            actual: first.Except(second).Count());

        static async Task<string[]> ReadIdsAsync(RunningService service)
        {
            var answer = await service.GetAsync<LessonsAnswer>("/api/v1/lessons");
            return [.. answer.Lessons.Select(lesson => lesson.Id)];
        }
    }

    [Fact]
    public async Task BrokenSubscriptionsStopTheStart()
    {
        await File.WriteAllTextAsync(path: Path.Combine(_data.Path, "webhooks.json"), contents: "{ \"sources\": ");
        await using var service = new RunningService(_data.Path, new FakeWebsite());

        Assert.Throws<InvalidDataFileException>(() => service.Client);
    }

    [Fact]
    public async Task ClientsThatAskTooMuchHaveToWait()
    {
        await using var service = await StartAsync(settings =>
        {
            settings["RequestBurst"] = "3";
            settings["RequestsPerMinute"] = "1";
        });

        for (int request = 0; request < 3; request++)
        {
            using var allowed = await service.Client.GetAsync("/api/v1/teachers");
            Assert.Equal(expected: HttpStatusCode.OK, actual: allowed.StatusCode);
        }
        using var rejected = await service.Client.GetAsync("/api/v1/teachers");
        using var health = await service.Client.GetAsync("/health/live");

        Assert.Equal(expected: HttpStatusCode.TooManyRequests, actual: rejected.StatusCode);
        double waitSeconds = rejected.Headers.RetryAfter!.Delta!.Value.TotalSeconds;
        Assert.InRange(actual: waitSeconds, low: 1, high: 60);
        Assert.Equal(expected: HttpStatusCode.OK, actual: health.StatusCode);
    }

    [Theory]
    [InlineData("10.0.0.1", "192.0.2.1", "192.0.2.2", HttpStatusCode.OK)]
    [InlineData("10.0.0.1", "192.0.2.1", "192.0.2.1", HttpStatusCode.TooManyRequests)]
    [InlineData("198.51.100.1", "192.0.2.1", "192.0.2.2", HttpStatusCode.TooManyRequests)]
    public async Task OnlyATrustedProxySaysWhoTheClientIs(
        string proxy,
        string first,
        string second,
        HttpStatusCode expected)
    {
        await using var service = await StartAsync(settings =>
        {
            settings["RequestBurst"] = "1";
            settings["RequestsPerMinute"] = "1";
            settings["TrustedProxies:0"] = "10.0.0.0/8";
        });

        using var firstAnswer = await AskAsync(first);
        using var secondAnswer = await AskAsync(second);

        Assert.Equal(expected: HttpStatusCode.OK, actual: firstAnswer.StatusCode);
        Assert.Equal(expected: expected, actual: secondAnswer.StatusCode);

        async Task<HttpResponseMessage> AskAsync(string client)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/teachers");
            request.Headers.Add(name: RunningService.AddressHeader, value: proxy);
            request.Headers.Add(name: "X-Forwarded-For", value: client);
            return await service.Client.SendAsync(request);
        }
    }

    [Fact]
    public async Task ThePublicApiIsOpenToOtherWebsites()
    {
        await using var service = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/teachers");
        request.Headers.Add(name: "Origin", value: "https://example.com");

        using var response = await service.Client.SendAsync(request);

        string allowedOrigin = Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.Equal(expected: "*", actual: allowedOrigin);
    }

    [Fact]
    public async Task OtherWebsitesCanAskWhetherAnAnswerChanged()
    {
        await using var service = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/teachers");
        request.Headers.Add(name: "Origin", value: "https://example.com");
        request.Headers.Add(name: "Access-Control-Request-Method", value: "GET");
        request.Headers.Add(name: "Access-Control-Request-Headers", value: "if-none-match");

        using var response = await service.Client.SendAsync(request);

        var allowed = Assert.Single(response.Headers.GetValues("Access-Control-Allow-Headers"));
        Assert.Equal(
            expected: "If-None-Match",
            actual: allowed,
            ignoreCase: true);
    }

    [Fact]
    public async Task TheApiDescribesItself()
    {
        await using var service = await StartAsync();

        var description = await service.Client.GetStringAsync("/openapi/v1.json");

        using var document = JsonDocument.Parse(description);
        var paths = document.RootElement.GetProperty("paths")
            .EnumerateObject()
            .Select(path => path.Name);
        Assert.Contains("/api/v1/lessons/now", paths);
        Assert.Contains("/api/v1/calendar.ics", paths);
    }
}
