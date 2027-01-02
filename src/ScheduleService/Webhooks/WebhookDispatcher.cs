using System.Collections.Immutable;

namespace ScheduleService.Webhooks;

/// <summary>Sends what the outbox holds and repeats what fails.</summary>
public sealed partial class WebhookDispatcher(
    WebhookSubscriptions subscriptions,
    WebhookOutbox outbox,
    WebhookSender sender,
    TimeProvider time,
    ILogger<WebhookDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromHours(1);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await subscriptions.LoadAsync(cancellationToken);
        await outbox.LoadAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var addition = outbox.WaitForAdditionAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            await SendDueAsync(stoppingToken);

            using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            var delayUntilNext = DelayUntilNext();
            var delay = Task.Delay(
                delayUntilNext,
                time,
                delayCancellation.Token);
            await Task.WhenAny(task1: addition, task2: delay);
            await delayCancellation.CancelAsync();
            if (addition.IsCompleted)
            {
                await addition;
                addition = outbox.WaitForAdditionAsync(stoppingToken);
            }
        }
    }

    private TimeSpan DelayUntilNext()
    {
        var pending = outbox.Pending;
        if (pending.IsEmpty)
        {
            return MaxDelay;
        }
        var delay = pending.Min(delivery => delivery.NextAttemptAt) - time.GetUtcNow();
        if (delay < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }
        return TimeSpan.FromTicks(Math.Min(delay.Ticks, MaxDelay.Ticks));
    }

    // A slow subscriber doesn't hold up the others. One subscriber gets one at a time.
    private async Task SendDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var dueBySubscription = outbox.Pending
            .Where(delivery => delivery.NextAttemptAt <= now)
            .GroupBy(delivery => delivery.SubscriptionId);
        await Parallel.ForEachAsync(
            dueBySubscription,
            cancellationToken,
            async (deliveries, token) =>
            {
                foreach (var delivery in deliveries)
                {
                    await SendAsync(delivery, token);
                }
            });
    }

    private async Task SendAsync(WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        var subscription = subscriptions.All.FirstOrDefault(subscription => subscription.Id == delivery.SubscriptionId);
        if (subscription is null)
        {
            outbox.Remove(delivery);
            return;
        }

        bool IsDeliveryFailure(Exception e)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }
            if (e is HttpRequestException or TaskCanceledException)
            {
                return true;
            }
            return false;
        }

        try
        {
            await sender.SendAsync(
                subscription,
                delivery,
                cancellationToken);
        }
        catch (Exception e) when (IsDeliveryFailure(e))
        {
            await PostponeAsync(
                delivery,
                e,
                cancellationToken);
            return;
        }
        outbox.Remove(delivery);
    }

    private async Task PostponeAsync(
        WebhookDelivery delivery,
        Exception failure,
        CancellationToken cancellationToken)
    {
        if (delivery.TryPostpone(time.GetUtcNow()) is not { } postponed)
        {
            LogGivenUp(
                failure,
                delivery: delivery.Id,
                webhook: delivery.SubscriptionId);
            outbox.Remove(delivery);
            return;
        }
        LogPostponed(
            delivery: delivery.Id,
            webhook: delivery.SubscriptionId,
            postponed.NextAttemptAt,
            reason: failure.Message);
        await outbox.SaveAsync(postponed, cancellationToken);
    }

    [LoggerMessage(LogLevel.Warning, "Delivery {Delivery} to webhook {Webhook} failed and is repeated at {NextAttemptAt}: {Reason}")]
    private partial void LogPostponed(
        string delivery,
        string webhook,
        DateTimeOffset nextAttemptAt,
        string reason);

    [LoggerMessage(LogLevel.Error, "Delivery {Delivery} to webhook {Webhook} failed for the last time")]
    private partial void LogGivenUp(
        Exception e,
        string delivery,
        string webhook);
}
