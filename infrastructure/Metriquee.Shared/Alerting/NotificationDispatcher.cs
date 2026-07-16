using Microsoft.Extensions.Logging;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     Routes an <see cref="AlertNotification" /> to the provider matching a channel's <c>Type</c>. All
///     registered <see cref="INotificationProvider" />s are indexed by their <c>Type</c> at construction,
///     so a new provider becomes routable just by being registered in DI.
/// </summary>
public sealed class NotificationDispatcher
{
    private readonly IReadOnlyDictionary<string, INotificationProvider> _providers;
    private readonly ILogger<NotificationDispatcher> _logger;

    public NotificationDispatcher(IEnumerable<INotificationProvider> providers, ILogger<NotificationDispatcher> logger)
    {
        _providers = providers.ToDictionary(p => p.Type, StringComparer.OrdinalIgnoreCase);
        _logger = logger;
    }

    public bool SupportsType(string type) => _providers.ContainsKey(type);

    public IReadOnlyCollection<string> SupportedTypes => _providers.Keys.ToList();

    /// <summary>Sends to a single channel. Caller decides which channels (e.g. only enabled ones) to target.</summary>
    public async Task<NotificationResult> SendAsync(
        AlertChannelDocument channel, AlertNotification notification, CancellationToken ct)
    {
        if (!_providers.TryGetValue(channel.Type, out var provider))
            return NotificationResult.Fail($"No provider registered for channel type '{channel.Type}'.");

        var result = await provider.SendAsync(notification, channel.Config, ct);
        if (!result.Success)
            _logger.LogWarning("Alert delivery to channel {ChannelId} ({Type}) failed: {Error}",
                channel.Id, channel.Type, result.Error);

        return result;
    }
}
