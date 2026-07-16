using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     Delivers alerts as a JSON <c>POST</c> to an arbitrary webhook URL. If the channel has a
///     <c>Secret</c>, the body is signed with HMAC-SHA256 and the hex digest sent as
///     <c>X-Metriquee-Signature: sha256=…</c> so receivers can verify authenticity. Only <c>http</c>/
///     <c>https</c> URLs are accepted.
/// </summary>
/// <remarks>
///     Self-hosted deployments may legitimately target internal hosts, so loopback/private addresses are
///     not blocked here. A hosted/SaaS deployment should add SSRF protection (resolve + reject internal
///     ranges, require https) before exposing this to untrusted operators.
/// </remarks>
public sealed class WebhookNotificationProvider(IHttpClientFactory httpClientFactory, ILogger<WebhookNotificationProvider> logger)
    : INotificationProvider
{
    private const string SignatureHeader = "X-Metriquee-Signature";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string Type => "webhook";

    public async Task<NotificationResult> SendAsync(
        AlertNotification notification, AlertChannelConfig config, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.Url))
            return NotificationResult.Fail("Webhook channel is missing 'url'.");
        if (!IsValidUrl(config.Url))
            return NotificationResult.Fail("Webhook 'url' must be an absolute http(s) URL.");

        var json = JsonSerializer.Serialize(ToPayload(notification), JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);

        var client = httpClientFactory.CreateClient(AlertingDefaults.HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, config.Url);
        request.Content = new ByteArrayContent(bytes);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");

        if (config.Headers is { Count: > 0 })
            foreach (var (key, value) in config.Headers)
                request.Headers.TryAddWithoutValidation(key, value);

        if (!string.IsNullOrEmpty(config.Secret))
            request.Headers.TryAddWithoutValidation(SignatureHeader, "sha256=" + Sign(bytes, config.Secret));

        try
        {
            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return NotificationResult.Ok();

            var body = await response.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Webhook delivery failed ({Status}): {Body}", (int)response.StatusCode, body);
            return NotificationResult.Fail($"Webhook returned {(int)response.StatusCode}.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Webhook delivery threw");
            return NotificationResult.Fail($"Webhook request failed: {ex.Message}");
        }
    }

    private static object ToPayload(AlertNotification n) => new
    {
        rule = n.RuleName,
        severity = n.Severity.ToString().ToLowerInvariant(),
        summary = n.Summary,
        appId = n.AppId,
        appName = n.AppName,
        environment = n.Environment,
        condition = n.Condition,
        observed = n.Observed,
        deepLink = n.DeepLink,
        timestamp = (n.Timestamp ?? DateTimeOffset.UtcNow).ToUniversalTime()
    };

    private static bool IsValidUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string Sign(byte[] body, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(body)).ToLowerInvariant();
    }
}
