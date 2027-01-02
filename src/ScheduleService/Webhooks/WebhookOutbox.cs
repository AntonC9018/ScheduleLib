using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.Extensions.Options;

namespace ScheduleService.Webhooks;

/// <summary>
/// The deliveries that haven't succeeded yet, with a file for each. They survive a restart.
/// </summary>
public sealed class WebhookOutbox(WebhookSubscriptions subscriptions, IOptions<ServiceOptions> options) : IDisposable
{
    private const string AllDeliveries = "*.json";
    private readonly string _directory = Path.Combine(options.Value.DataDirectory, "deliveries");
    private readonly ConcurrentDictionary<string, WebhookDelivery> _pending = new();
    private readonly SemaphoreSlim _added = new(initialCount: 0);

    /// <summary>The oldest first.</summary>
    public ImmutableArray<WebhookDelivery> Pending
    {
        get
        {
            return
            [
                .. _pending.Values.OrderBy(delivery => delivery.CreatedAt)
                    .ThenBy(delivery => delivery.Id, StringComparer.Ordinal),
            ];
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        foreach (var path in Directory.EnumerateFiles(path: _directory, searchPattern: AllDeliveries))
        {
            if (await AtomicFile.TryReadAsync<WebhookDelivery>(path, cancellationToken) is { } delivery)
            {
                _pending[delivery.Id] = delivery;
            }
        }
    }

    public async Task AddAsync(TimetableChange change, CancellationToken cancellationToken)
    {
        foreach (var subscription in subscriptions.All)
        {
            if (WebhookDelivery.TryCreate(subscription, change) is not { } delivery)
            {
                continue;
            }
            if (_pending.ContainsKey(delivery.Id))
            {
                continue;
            }
            await SaveAsync(delivery, cancellationToken);
        }
        _added.Release();
    }

    public async Task SaveAsync(WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        await AtomicFile.WriteAsync(
            PathOf(delivery),
            delivery,
            cancellationToken);
        _pending[delivery.Id] = delivery;
    }

    public void Remove(WebhookDelivery delivery)
    {
        File.Delete(PathOf(delivery));
        _pending.TryRemove(delivery.Id, out _);
    }

    /// <summary>Forgets what a removed subscription hasn't received yet.</summary>
    public void RemoveAllFor(string subscriptionId)
    {
        foreach (var delivery in Pending.Where(delivery => delivery.SubscriptionId == subscriptionId))
        {
            Remove(delivery);
        }
    }

    /// <summary>Returns when something was added since the last call.</summary>
    public async Task WaitForAdditionAsync(CancellationToken cancellationToken)
    {
        await _added.WaitAsync(cancellationToken);
    }

    public void Dispose()
    {
        _added.Dispose();
    }

    private string PathOf(WebhookDelivery delivery) => Path.Combine(_directory, $"{delivery.Id}.json");
}
