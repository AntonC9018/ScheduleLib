using System.Collections.Concurrent;
using System.Net;

namespace ScheduleService.Tests;

internal sealed record ReceivedWebhook(
    Uri Url,
    string Delivery,
    string Timestamp,
    string Signature,
    string Body);

/// <summary>Receives what the service sends to any address.</summary>
internal sealed class FakeSubscriber : HttpMessageHandler
{
    private readonly ConcurrentQueue<ReceivedWebhook> _received = new();

    public HttpStatusCode Answer { get; set; } = HttpStatusCode.NoContent;
    public IReadOnlyCollection<ReceivedWebhook> Received => _received;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        _received.Enqueue(new(
            request.RequestUri!,
            Header("X-Schedule-Delivery"),
            Header("X-Schedule-Timestamp"),
            Header("X-Schedule-Signature"),
            await request.Content!.ReadAsStringAsync(cancellationToken)));
        return new(Answer);

        string Header(string name) => Assert.Single(request.Headers.GetValues(name));
    }
}
