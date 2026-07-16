using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     Delivers alerts to a Telegram chat via the Bot API
///     (<c>POST https://api.telegram.org/bot&lt;token&gt;/sendMessage</c>). The message is sent as HTML, so
///     dynamic fields are HTML-escaped to avoid breaking the markup.
/// </summary>
public sealed class TelegramNotificationProvider(IHttpClientFactory httpClientFactory, ILogger<TelegramNotificationProvider> logger)
    : INotificationProvider
{
    public string Type => "telegram";

    public async Task<NotificationResult> SendAsync(
        AlertNotification notification, AlertChannelConfig config, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.BotToken))
            return NotificationResult.Fail("Telegram channel is missing 'botToken'.");
        if (string.IsNullOrWhiteSpace(config.ChatId))
            return NotificationResult.Fail("Telegram channel is missing 'chatId'.");

        var client = httpClientFactory.CreateClient(AlertingDefaults.HttpClientName);
        var url = $"https://api.telegram.org/bot{config.BotToken}/sendMessage";
        var payload = new
        {
            chat_id = config.ChatId,
            text = BuildHtml(notification),
            parse_mode = "HTML",
            disable_web_page_preview = true
        };

        try
        {
            using var response = await client.PostAsJsonAsync(url, payload, ct);
            if (response.IsSuccessStatusCode) return NotificationResult.Ok();

            var body = await response.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Telegram delivery failed ({Status}): {Body}", (int)response.StatusCode, body);
            return NotificationResult.Fail($"Telegram returned {(int)response.StatusCode}: {Truncate(body, 200)}");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Telegram delivery threw");
            return NotificationResult.Fail($"Telegram request failed: {ex.Message}");
        }
    }

    private static string BuildHtml(AlertNotification n)
    {
        var sb = new StringBuilder();
        sb.Append("<b>").Append(SeverityTag(n.Severity)).Append(' ').Append(Esc(n.Summary)).Append("</b>\n");
        sb.Append(Esc(n.RuleName));

        if (!string.IsNullOrEmpty(n.AppName))
        {
            sb.Append("\nApp: <b>").Append(Esc(n.AppName)).Append("</b>");
            if (!string.IsNullOrEmpty(n.Environment)) sb.Append(" [").Append(Esc(n.Environment)).Append(']');
        }

        if (!string.IsNullOrEmpty(n.Condition))
        {
            sb.Append('\n').Append(Esc(n.Condition));
            if (!string.IsNullOrEmpty(n.Observed)) sb.Append(": ").Append(Esc(n.Observed));
        }

        var ts = n.Timestamp ?? DateTimeOffset.UtcNow;
        sb.Append("\n<i>").Append(ts.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss")).Append(" UTC</i>");

        if (!string.IsNullOrEmpty(n.DeepLink))
            sb.Append("\n<a href=\"").Append(Esc(n.DeepLink)).Append("\">Open in Metriquee</a>");

        return sb.ToString();
    }

    private static string SeverityTag(AlertSeverity s) => s switch
    {
        AlertSeverity.Critical => "🔴 CRITICAL",
        AlertSeverity.Warning => "🟠 WARNING",
        _ => "🔵 INFO"
    };

    private static string Esc(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}
