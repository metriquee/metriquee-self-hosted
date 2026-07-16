namespace Metriquee.Shared.Alerting;

/// <summary>
///     A pluggable notification channel. Register one implementation per channel type; the
///     <see cref="NotificationDispatcher" /> resolves the right one by <see cref="Type" />. Adding a new
///     channel (Slack, Discord, email, …) is a new class + a DI registration — nothing else changes.
/// </summary>
public interface INotificationProvider
{
    /// <summary>The channel <c>Type</c> discriminator this provider handles (e.g. "telegram", "webhook").</summary>
    string Type { get; }

    Task<NotificationResult> SendAsync(AlertNotification notification, AlertChannelConfig config, CancellationToken ct);
}
