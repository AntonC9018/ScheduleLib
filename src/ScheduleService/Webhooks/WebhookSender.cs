using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace ScheduleService.Webhooks;

/// <summary>Posts a signed delivery to its subscriber.</summary>
public sealed class WebhookSender(HttpClient http, TimeProvider time)
{
    public const string SignatureHeader = "X-Schedule-Signature";
    public const string TimestampHeader = "X-Schedule-Timestamp";
    public const string DeliveryHeader = "X-Schedule-Delivery";

    public async Task SendAsync(
        WebhookSubscription subscription,
        WebhookDelivery delivery,
        CancellationToken cancellationToken)
    {
        var timestamp = time.GetUtcNow()
            .ToUnixTimeSeconds()
            .ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, subscription.Url);
        request.Content = new StringContent(
            delivery.Body,
            Encoding.UTF8,
            new MediaTypeHeaderValue("application/json"));
        var signature = Sign(
            secret: subscription.Secret,
            timestamp: timestamp,
            body: delivery.Body);
        request.Headers.Add(name: DeliveryHeader, value: delivery.Id);
        request.Headers.Add(name: TimestampHeader, value: timestamp);
        request.Headers.Add(name: SignatureHeader, value: signature);
        using var response = await http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>The timestamp is signed too, so a receiver can turn away old requests sent again.</summary>
    public static string Sign(
        string secret,
        string timestamp,
        string body)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        var signed = Encoding.UTF8.GetBytes($"{timestamp}.{body}");
        var hash = HMACSHA256.HashData(key: key, source: signed);
        var signature = Convert.ToHexStringLower(hash);
        return $"sha256={signature}";
    }
}
