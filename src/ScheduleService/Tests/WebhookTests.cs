using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ScheduleService.Api;
using ScheduleService.Updates;
using ScheduleService.Webhooks;

namespace ScheduleService.Tests;

/// <summary>Webhooks from a changed file on the website to the subscriber.</summary>
public sealed class WebhookTests : IDisposable
{
    private const string Path = "/api/v1/webhooks";
    private const string Subscriber = "https://subscriber.example/schedule";
    private readonly TestTempDirectory _data = new("schedule-service");

    public void Dispose()
    {
        _data.Dispose();
    }

    private static async Task<CreatedWebhookAnswer> SubscribeAsync(RunningService service, object? filter = null)
    {
        using var response = await service.SendAsAdminAsync(
            HttpMethod.Post,
            Path,
            filter ?? new
            {
                url = Subscriber,
            });
        Assert.Equal(expected: HttpStatusCode.Created, actual: response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedWebhookAnswer>(ServiceJson.Options);
        return Assert.IsType<CreatedWebhookAnswer>(created);
    }

    private static async Task ChangeWebsiteAsync(RunningService service)
    {
        service.Website.Version = FakeWebsite.SecondVersion;
        await service.PassAsync(TimeSpan.FromHours(1));
        await service.WaitForCheckAsync();
    }

    private static WebhookEvent Read(ReceivedWebhook received)
    {
        var content = JsonSerializer.Deserialize<WebhookEvent>(received.Body, ServiceJson.Options);
        return Assert.IsType<WebhookEvent>(content);
    }

    [Fact]
    public async Task SubscribersReceiveEachChangeOnceAndSigned()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        var before = await service.GetAsync<StatusAnswer>("/api/v1/status");
        var webhook = await SubscribeAsync(service);

        await ChangeWebsiteAsync(service);
        await RunningService.WaitUntilAsync(() => service.Subscriber.Received.Count > 0);
        await service.PassAsync(TimeSpan.FromHours(1));
        await service.WaitForCheckAsync();

        var received = Assert.Single(service.Subscriber.Received);
        var after = await service.GetAsync<StatusAnswer>("/api/v1/status");
        var content = Read(received);
        Assert.Equal(expected: new(Subscriber), actual: received.Url);
        Assert.Equal(expected: WebhookEvent.Changed, actual: content.Type);
        Assert.Equal(expected: before.Version, actual: content.PreviousVersion);
        Assert.Equal(expected: after.Version, actual: content.Version);
        Assert.NotEqual(expected: before.Version, actual: after.Version);
        var expected = LessonIdentity.Keep(
            before: ImportedFixture.FirstProjection,
            after: ImportedFixture.SecondProjection);
        var changes = TimetableDiff.Compare(before: ImportedFixture.FirstProjection, after: expected);
        Assert.Equal(expected: changes.Length, actual: content.Changes.Length);
        string signature = WebhookSender.Sign(
            secret: webhook.Secret,
            timestamp: received.Timestamp,
            body: received.Body);
        Assert.Equal(expected: signature, actual: received.Signature);
        Assert.Contains(expectedSubstring: "changedFields", actualString: received.Body);
    }

    [Fact]
    public async Task TheFirstImportIsNotAChange()
    {
        var website = new FakeWebsite
        {
            IsDown = true,
        };
        await using var service = new RunningService(_data.Path, website);
        var subscription = new WebhookSubscription(
            Id: "first",
            Url: new(Subscriber),
            Secret: "secret",
            Groups: [],
            Teachers: [],
            CreatedAt: service.Time.GetUtcNow());
        await service.Services.GetRequiredService<WebhookSubscriptions>()
            .AddAsync(subscription, CancellationToken.None);
        await service.WaitForCheckAsync();

        website.IsDown = false;
        await service.PassAsync(TimeSpan.FromMinutes(5));
        await service.WaitForCheckAsync();
        await service.PassAsync(TimeSpan.FromMinutes(5));

        Assert.Empty(service.Subscriber.Received);
    }

    [Fact]
    public async Task ASubscriberOfAGroupReceivesOnlyItsChanges()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        var changes = TimetableDiff.Compare(
            before: ImportedFixture.FirstProjection,
            after: ImportedFixture.SecondProjection);
        var group = changes.SelectMany(change => (change.After ?? change.Before!).Attendance)
            .Select(attendance => attendance.Group)
            .First();
        var webhook = await SubscribeAsync(
            service,
            new
            {
                url = Subscriber,
                groups = new[]
                {
                    group.ToLowerInvariant(),
                },
            });
        Assert.Equal<string>(expected: [group], actual: webhook.Webhook.Groups);

        await ChangeWebsiteAsync(service);
        await RunningService.WaitUntilAsync(() => service.Subscriber.Received.Count > 0);

        var content = Read(Assert.Single(service.Subscriber.Received));
        Assert.InRange(actual: content.Changes.Length, low: 1, high: changes.Length - 1);
        Assert.All(content.Changes, change =>
        {
            var attendance = new[]
                {
                    change.Before,
                    change.After,
                }
                .SelectMany(lesson => lesson?.Attendance ?? []);
            Assert.Contains(attendance, students => students.Group == group);
        });
    }

    [Fact]
    public async Task AFailedDeliveryIsRepeatedEvenAfterARestart()
    {
        string delivery;
        await using (var service = await RunningService.StartAsync(_data.Path))
        {
            await SubscribeAsync(service);
            service.Subscriber.Answer = HttpStatusCode.InternalServerError;
            await ChangeWebsiteAsync(service);
            var outbox = service.Services.GetRequiredService<WebhookOutbox>();
            await RunningService.WaitUntilAsync(() => outbox.Pending is [{ FailedAttempts: 1 }]);
            await service.PassAsync(TimeSpan.FromMinutes(1));
            await RunningService.WaitUntilAsync(() => outbox.Pending is [{ FailedAttempts: 2 }]);
            delivery = Assert.Single(service.Subscriber.Received.Select(received => received.Delivery)
                .Distinct());
        }

        await using var restarted = new RunningService(
            _data.Path,
            new FakeWebsite
            {
                Version = FakeWebsite.SecondVersion,
            });
        restarted.Time.Advance(TimeSpan.FromHours(2));
        _ = restarted.Client;
        await RunningService.WaitUntilAsync(() => restarted.Subscriber.Received.Count == 1);
        var received = Assert.Single(restarted.Subscriber.Received);
        Assert.Equal(expected: delivery, actual: received.Delivery);
        await RunningService.WaitUntilAsync(
            () => !Directory.EnumerateFiles(System.IO.Path.Combine(_data.Path, "deliveries"))
                .Any());
    }

    [Fact]
    public async Task AnUnreachableSubscriberIsGivenUpInTheEnd()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        await SubscribeAsync(service);
        service.Subscriber.Answer = HttpStatusCode.Found;
        await ChangeWebsiteAsync(service);
        var outbox = service.Services.GetRequiredService<WebhookOutbox>();

        for (int attempt = 1; attempt <= 6; attempt++)
        {
            int expected = attempt;
            bool IsRecorded(WebhookDelivery pending) => pending.FailedAttempts == expected;

            await RunningService.WaitUntilAsync(() => service.Subscriber.Received.Count == expected);
            await RunningService.WaitUntilAsync(() => outbox.Pending.All(IsRecorded));
            if (!outbox.Pending.IsEmpty)
            {
                await service.PassAsync(outbox.Pending[0].NextAttemptAt - service.Time.GetUtcNow());
            }
        }

        Assert.Empty(outbox.Pending);
        await service.PassAsync(TimeSpan.FromDays(1));
        Assert.Equal(expected: 6, actual: service.Subscriber.Received.Count);
    }

    [Fact]
    public async Task OtherSemesterDatesAreAnnouncedToThoseTheyConcern()
    {
        const string teacherAddress = "https://subscriber.example/teacher";
        const string groupAddress = "https://subscriber.example/group";
        const string otherGroupAddress = "https://subscriber.example/other-group";
        var timetable = ImportedFixture.FirstProjection;
        var firstYear = timetable.Groups.Where(group => group.Grade == 1)
            .Select(group => group.Name)
            .ToHashSet();
        var lesson = timetable.Lessons.First(
            lesson => lesson.Teachers.Length > 0 && firstYear.Contains(lesson.Attendance[0].Group));
        var group = lesson.Attendance[0].Group;
        await using var service = await RunningService.StartAsync(_data.Path);
        await SubscribeAsync(service, new { url = teacherAddress, teachers = new[] { lesson.Teachers[0] } });
        await SubscribeAsync(service, new { url = groupAddress, groups = new[] { group } });
        await SubscribeAsync(service, new { url = otherGroupAddress, groups = new[] { "IA2401" } });

        service.Website.TeachingDates[0] = "01.09.2026 – 20.12.2026";
        await service.PassAsync(TimeSpan.FromHours(1));
        await service.WaitForCheckAsync();
        await RunningService.WaitUntilAsync(() => service.Subscriber.Received.Count == 2);
        await service.PassAsync(TimeSpan.FromMinutes(5));

        var received = service.Subscriber.Received.ToDictionary(
            keySelector: received => received.Url.OriginalString,
            elementSelector: Read);
        Assert.Equal(expected: [groupAddress, teacherAddress], actual: received.Keys.Order());
        Assert.All(received.Values, content => Assert.Equal(expected: WebhookEvent.Changed, actual: content.Type));
        Assert.All(received.Values, content => Assert.Empty(content.Changes));
        var change = Assert.Single(received[groupAddress].TeachingPeriodChanges);
        Assert.Equal(expected: group, actual: change.Group);
        var before = Assert.Single(change.Before);
        var after = Assert.Single(change.After);
        Assert.Equal(expected: new(year: 2026, month: 12, day: 14), actual: before.EndInclusive);
        Assert.Equal(expected: new(year: 2026, month: 12, day: 20), actual: after.EndInclusive);
        Assert.Contains(received[teacherAddress].TeachingPeriodChanges, other => other.Group == group);
    }

    [Fact]
    public async Task AChangeIsAnnouncedOnlyOnceItIsServed()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        await SubscribeAsync(service);
        var outbox = service.Services.GetRequiredService<WebhookOutbox>();
        var served = service.Services.GetRequiredService<CurrentTimetable>()
            .Get();
        var change = new TimetableChange(
            PreviousVersion: served.Version,
            PreviousChangedAt: served.ChangedAt,
            Version: "next",
            ChangedAt: served.ChangedAt + TimeSpan.FromMinutes(1),
            served.Timetable.Term,
            IsOtherSemester: true,
            Lessons: [],
            TeachingPeriods: []);

        await outbox.AddAsync(change, CancellationToken.None);
        outbox.Release(served.ChangedAt);
        await service.PassAsync(TimeSpan.FromMinutes(5));
        await service.PassAsync(TimeSpan.FromMinutes(5));
        Assert.Empty(service.Subscriber.Received);
        Assert.Single(outbox.Pending);

        outbox.Release(change.ChangedAt);
        await RunningService.WaitUntilAsync(() => service.Subscriber.Received.Count == 1);
    }

    [Fact]
    public async Task ANewSemesterIsAnnouncedWithoutEveryLesson()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        await SubscribeAsync(service);

        Array.Fill(service.Website.TeachingDates, "01.02.2027 – 01.05.2027");
        await ChangeWebsiteAsync(service);
        await RunningService.WaitUntilAsync(() => service.Subscriber.Received.Count > 0);

        var content = Read(Assert.Single(service.Subscriber.Received));
        Assert.Equal(expected: WebhookEvent.Replaced, actual: content.Type);
        Assert.Equal(expected: new(2026, ScheduleLib.Dates.Semester.Sem2), actual: content.Term);
        Assert.Empty(content.Changes);
    }

    [Fact]
    public async Task WebhooksCanBeListedAndRemoved()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        var webhook = await SubscribeAsync(service);

        using var list = await service.SendAsAdminAsync(HttpMethod.Get, Path);
        var listed = await list.Content.ReadAsStringAsync();
        using var removed = await service.SendAsAdminAsync(HttpMethod.Delete, $"{Path}/{webhook.Webhook.Id}");
        using var removedAgain = await service.SendAsAdminAsync(HttpMethod.Delete, $"{Path}/{webhook.Webhook.Id}");
        await ChangeWebsiteAsync(service);
        await service.PassAsync(TimeSpan.FromMinutes(5));

        Assert.Contains(expectedSubstring: webhook.Webhook.Id, actualString: listed);
        Assert.DoesNotContain(expectedSubstring: webhook.Secret, actualString: listed);
        Assert.Equal(expected: HttpStatusCode.NoContent, actual: removed.StatusCode);
        Assert.Equal(expected: HttpStatusCode.NotFound, actual: removedAgain.StatusCode);
        Assert.Empty(service.Subscriber.Received);
    }

    [Theory]
    [InlineData("ftp://subscriber.example")]
    [InlineData("/relative")]
    public async Task OnlyWebAddressesCanSubscribe(string url)
    {
        await using var service = await RunningService.StartAsync(_data.Path);

        using var response = await service.SendAsAdminAsync(
            HttpMethod.Post,
            Path,
            new
            {
                url,
            });

        Assert.Equal(expected: HttpStatusCode.BadRequest, actual: response.StatusCode);
    }

    [Fact]
    public async Task AGroupIsNamedOnceHoweverItIsWritten()
    {
        await using var service = await RunningService.StartAsync(_data.Path);

        var webhook = await SubscribeAsync(
            service,
            new
            {
                url = Subscriber,
                groups = new[] { "IA2401", "ia-2401" },
            });

        Assert.Equal<string>(expected: ["IA2401"], actual: webhook.Webhook.Groups);
    }

    [Fact]
    public async Task AListWithoutNamesIsRejected()
    {
        await using var service = await RunningService.StartAsync(_data.Path);

        using var response = await service.SendAsAdminAsync(
            HttpMethod.Post,
            Path,
            new
            {
                url = Subscriber,
                teachers = new string?[] { null },
            });

        Assert.Equal(expected: HttpStatusCode.BadRequest, actual: response.StatusCode);
    }

    [Fact]
    public async Task ARemovedWebhookLeavesNoDeliveries()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        var webhook = await SubscribeAsync(service);
        service.Subscriber.Answer = HttpStatusCode.InternalServerError;
        await ChangeWebsiteAsync(service);
        var outbox = service.Services.GetRequiredService<WebhookOutbox>();
        await RunningService.WaitUntilAsync(() => outbox.Pending is [{ FailedAttempts: 1 }]);

        using var removed = await service.SendAsAdminAsync(HttpMethod.Delete, $"{Path}/{webhook.Webhook.Id}");

        Assert.Equal(expected: HttpStatusCode.NoContent, actual: removed.StatusCode);
        Assert.Empty(outbox.Pending);
        string deliveries = System.IO.Path.Combine(_data.Path, "deliveries");
        Assert.Empty(Directory.EnumerateFiles(deliveries));
    }

    [Fact]
    public async Task ABodyIsNotReadWithoutTheKey()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        using var content = new StringContent(
            content: "{ broken",
            Encoding.UTF8,
            mediaType: "application/json");

        using var response = await service.Client.PostAsync(Path, content);

        Assert.Equal(expected: HttpStatusCode.Unauthorized, actual: response.StatusCode);
    }

    [Fact]
    public async Task TheSchemeOfTheKeyHasNoCase()
    {
        await using var service = await RunningService.StartAsync(_data.Path);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Authorization = new(scheme: "bearer", parameter: RunningService.AdminKey);

        using var response = await service.Client.SendAsync(request);

        Assert.Equal(expected: HttpStatusCode.OK, actual: response.StatusCode);
    }

    [Fact]
    public async Task OnlyTheHolderOfTheKeyManagesWebhooks()
    {
        await using var service = await RunningService.StartAsync(_data.Path);

        using var anonymous = await service.Client.GetAsync(Path);
        using var wrong = new HttpRequestMessage(HttpMethod.Get, Path);
        wrong.Headers.Authorization = new(scheme: "Bearer", parameter: "a wrong key for tests");
        using var refused = await service.Client.SendAsync(wrong);

        Assert.Equal(expected: HttpStatusCode.Unauthorized, actual: anonymous.StatusCode);
        Assert.Equal(expected: HttpStatusCode.Unauthorized, actual: refused.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task WithoutAKeyNobodyManagesWebhooks(string? adminKey)
    {
        void SetKey(Dictionary<string, string?> settings) => settings["AdminKey"] = adminKey;

        await using var service = await RunningService.StartAsync(_data.Path, SetKey);

        using var response = await service.SendAsAdminAsync(HttpMethod.Get, Path);

        Assert.Equal(expected: HttpStatusCode.Forbidden, actual: response.StatusCode);
    }
}
