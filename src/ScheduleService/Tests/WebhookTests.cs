using System.Net;
using System.Net.Http.Json;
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
        Assert.Equal(
            expected: TimetableDiff.Compare(before: ImportedFixture.FirstProjection, after: expected)
                .Length,
            actual: content.Changes.Length);
        Assert.Equal(
            expected: WebhookSender.Sign(
                webhook.Secret,
                received.Timestamp,
                received.Body),
            actual: received.Signature);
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
        await service.Services.GetRequiredService<WebhookSubscriptions>()
            .AddAsync(
                new(
                    "first",
                    new(Subscriber),
                    "secret",
                    [],
                    [],
                    service.Time.GetUtcNow()),
                CancellationToken.None);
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
        var changes = TimetableDiff.Compare(ImportedFixture.FirstProjection, ImportedFixture.SecondProjection);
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
        Assert.InRange(content.Changes.Length, 1, changes.Length - 1);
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
        Assert.Equal(expected: delivery, actual: Assert.Single(restarted.Subscriber.Received).Delivery);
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
            await RunningService.WaitUntilAsync(() => service.Subscriber.Received.Count == expected);
            await RunningService.WaitUntilAsync(() => outbox.Pending.All(pending => pending.FailedAttempts == expected));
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
    public async Task OnlyTheHolderOfTheKeyManagesWebhooks()
    {
        await using var service = await RunningService.StartAsync(_data.Path);

        using var anonymous = await service.Client.GetAsync(Path);
        using var wrong = new HttpRequestMessage(HttpMethod.Get, Path);
        wrong.Headers.Authorization = new("Bearer", "a wrong key for tests");
        using var refused = await service.Client.SendAsync(wrong);

        Assert.Equal(expected: HttpStatusCode.Unauthorized, actual: anonymous.StatusCode);
        Assert.Equal(expected: HttpStatusCode.Unauthorized, actual: refused.StatusCode);
    }

    [Fact]
    public async Task WithoutAKeyNobodyManagesWebhooks()
    {
        await using var service = await RunningService.StartAsync(
            _data.Path,
            settings => settings.Remove("AdminKey"));

        using var response = await service.SendAsAdminAsync(HttpMethod.Get, Path);

        Assert.Equal(expected: HttpStatusCode.Forbidden, actual: response.StatusCode);
    }
}
