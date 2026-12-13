namespace Metriquee.Shared.Alerting;

/// <summary>
///     Provider-specific delivery settings for a channel. A superset across provider types — each provider
///     reads only the fields it needs (Telegram: <see cref="BotToken" /> + <see cref="ChatId" />; Webhook:
///     <see cref="Url" /> + optional <see cref="Secret" /> + <see cref="Headers" />). Secret-bearing fields
///     (<see cref="BotToken" />, <see cref="Secret" />, header values) are stored encrypted by
///     <see cref="AlertChannelStore" /> and masked when read back through the API.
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

    /// <summary>A copy with every secret-bearing value passed through <paramref name="transform" />.</summary>
    public AlertChannelConfig MapSecrets(Func<string?, string?> transform) => new()
    {
        BotToken = transform(BotToken),
        ChatId = ChatId,
        Url = Url,
        Secret = transform(Secret),
        Headers = Headers?.ToDictionary(h => h.Key, h => transform(h.Value) ?? string.Empty)
    };
}
