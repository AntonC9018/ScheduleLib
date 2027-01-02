using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Webhooks;

/// <summary>What subscribers receive.</summary>
public sealed record WebhookEvent
{
    public const string Changed = "schedule.changed";
    public const string Replaced = "schedule.replaced";

    public required string Type { get; init; }
    public required DateTimeOffset ChangedAt { get; init; }
    public required string Version { get; init; }
    public required string PreviousVersion { get; init; }
    public required Term Term { get; init; }

    /// <summary>Empty when the timetable of another semester took over.</summary>
    public required ImmutableArray<LessonChange> Changes { get; init; }

    /// <summary>Empty when the timetable of another semester took over.</summary>
    public required ImmutableArray<TeachingPeriodChange> TeachingPeriodChanges { get; init; }
}

/// <param name="Id">The same each time the delivery is attempted.</param>
/// <param name="SubscriptionId">Who receives it.</param>
/// <param name="Body">The JSON of a <see cref="WebhookEvent"/>.</param>
/// <param name="CreatedAt">When the change was seen.</param>
/// <param name="FailedAttempts">How many times it couldn't be delivered.</param>
/// <param name="NextAttemptAt">When to try next.</param>
public sealed record WebhookDelivery(
    string Id,
    string SubscriptionId,
    string Body,
    DateTimeOffset CreatedAt,
    int FailedAttempts,
    DateTimeOffset NextAttemptAt)
{
    private static readonly ImmutableArray<TimeSpan> RetryDelays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(12),
    ];

    /// <summary>Null when none of the changes concern the subscription.</summary>
    public static WebhookDelivery? TryCreate(WebhookSubscription subscription, TimetableChange change)
    {
        var lessons = change.Lessons.Where(subscription.Wants)
            .ToImmutableArray();
        var teachingPeriods = change.TeachingPeriods.Where(subscription.Wants)
            .ToImmutableArray();
        bool concernsSubscription = change.IsOtherSemester || !lessons.IsEmpty || !teachingPeriods.IsEmpty;
        if (!concernsSubscription)
        {
            return null;
        }

        var content = new WebhookEvent
        {
            Type = change.IsOtherSemester
                ? WebhookEvent.Replaced
                : WebhookEvent.Changed,
            ChangedAt = change.ChangedAt,
            Version = change.Version,
            PreviousVersion = change.PreviousVersion,
            Term = change.Term,
            Changes = lessons,
            TeachingPeriodChanges = teachingPeriods,
        };
        var id = IdFor(subscription, change);
        var body = JsonSerializer.Serialize(content, ServiceJson.Options);
        return new(
            Id: id,
            SubscriptionId: subscription.Id,
            Body: body,
            CreatedAt: change.ChangedAt,
            FailedAttempts: 0,
            NextAttemptAt: change.ChangedAt);
    }

    /// <summary>Null when there were enough attempts.</summary>
    public WebhookDelivery? TryPostpone(DateTimeOffset now)
    {
        if (FailedAttempts >= RetryDelays.Length)
        {
            return null;
        }
        return this with
        {
            FailedAttempts = FailedAttempts + 1,
            NextAttemptAt = now + RetryDelays[FailedAttempts],
        };
    }

    private static string IdFor(WebhookSubscription subscription, TimetableChange change)
    {
        var identity = $"{subscription.Id}:{change.Identity}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return Convert.ToHexStringLower(hash)[..32];
    }
}
