namespace Metriquee.Shared.Alerting;

/// <summary>
///     Provider-specific delivery settings for a channel. A superset across provider types — each provider
///     reads only the fields it needs (Telegram: <see cref="BotToken" /> + <see cref="ChatId" />; Webhook:
///     <see cref="Url" /> + optional <see cref="Secret" /> + <see cref="Headers" />). Secret-bearing fields
///     (<see cref="BotToken" />, <see cref="Secret" />) are masked when read back through the API.
/// </summary>
public sealed class AlertChannelConfig
{
    // Telegram
    public string? BotToken { get; set; }
    public string? ChatId { get; set; }

    // Webhook
    public string? Url { get; set; }
    public string? Secret { get; set; }
    public Dictionary<string, string>? Headers { get; set; }
}
