namespace Metriquee.Shared.Alerting;

/// <summary>
///     A provider-agnostic alert message. Providers format it for their medium (Telegram → text/HTML,
///     webhook → structured JSON). The same shape carries both real fired alerts (M5) and the "send test"
///     message used to verify a channel.
/// </summary>
public sealed record AlertNotification(
    string RuleName,
    AlertSeverity Severity,
    string Summary,
    string? AppId = null,
    string? AppName = null,
    string? Environment = null,
    string? Condition = null,
    string? Observed = null,
    string? DeepLink = null,
    DateTimeOffset? Timestamp = null);

/// <summary>Outcome of a single delivery attempt — providers return this instead of throwing.</summary>
public sealed record NotificationResult(bool Success, string? Error = null)
{
    public static NotificationResult Ok() => new(true);
    public static NotificationResult Fail(string error) => new(false, error);
}
