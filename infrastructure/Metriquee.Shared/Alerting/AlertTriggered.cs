namespace Metriquee.Shared.Alerting;

/// <summary>
///     The message published to the <c>alerts</c> queue when a rule fires (or recovers). It carries
///     everything the delivery consumer needs to fan out without re-loading the rule: the channel ids to
///     hit, the human-readable summary, and the severity/condition metadata that becomes the
///     <see cref="AlertNotification" /> and the <c>alert_history</c> row.
///
///     Detection and delivery are decoupled (see <c>RabbitMqSettings.AlertsQueueName</c>): the publisher
///     (inline detector or scheduled evaluator) owns the cooldown/recovery decision via
///     <see cref="AlertStateStore" /> <em>before</em> publishing, so the consumer is a dumb fan-out.
/// </summary>
public sealed record AlertTriggered(
    string RuleId,
    string RuleName,
    string ConditionType,
    string Severity,
    string Summary,
    IReadOnlyList<string> ChannelIds,
    DateTimeOffset FiredAt,
    bool IsRecovery = false,
    string? AppId = null,
    string? AppName = null,
    string? Environment = null,
    string? Observed = null,
    string? DeepLink = null);
