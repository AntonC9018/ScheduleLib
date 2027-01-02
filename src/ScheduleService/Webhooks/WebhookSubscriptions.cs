using System.Collections.Immutable;
using Microsoft.Extensions.Options;

namespace ScheduleService.Webhooks;

/// <summary>The stored subscriptions. All of them are also kept in memory.</summary>
public sealed class WebhookSubscriptions(IOptions<ServiceOptions> options) : IDisposable
{
    private readonly string _path = Path.Combine(options.Value.DataDirectory, "webhooks.json");
    private readonly SemaphoreSlim _writer = new(initialCount: 1);
    private ImmutableArray<WebhookSubscription> _subscriptions = [];

    public ImmutableArray<WebhookSubscription> All => _subscriptions;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (await AtomicFile.TryReadAsync<WebhookSubscription[]>(_path, cancellationToken) is { } stored)
        {
            _subscriptions = [.. stored];
        }
    }

    public async Task AddAsync(WebhookSubscription subscription, CancellationToken cancellationToken)
    {
        await ReplaceAsync(
            current => current.Add(subscription),
            cancellationToken);
    }

    public async Task RemoveAsync(string id, CancellationToken cancellationToken)
    {
        await ReplaceAsync(
            Remove,
            cancellationToken);

        ImmutableArray<WebhookSubscription> Remove(ImmutableArray<WebhookSubscription> current)
        {
            var remaining = current.RemoveAll(subscription => subscription.Id == id);
            if (remaining.Length == current.Length)
            {
                throw new UnknownWebhookException(id);
            }
            return remaining;
        }
    }

    public void Dispose()
    {
        _writer.Dispose();
    }

    private async Task ReplaceAsync(
        Func<ImmutableArray<WebhookSubscription>, ImmutableArray<WebhookSubscription>> replace,
        CancellationToken cancellationToken)
    {
        await _writer.WaitAsync(cancellationToken);
        try
        {
            var replaced = replace(_subscriptions);
            await AtomicFile.WriteAsync(
                _path,
                replaced,
                cancellationToken);
            _subscriptions = replaced;
        }
        finally
        {
            _writer.Release();
        }
    }
}
