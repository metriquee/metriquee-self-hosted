using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     Per-dedupe-key runtime state for a rule (Mongo collection <c>alert_state</c>, db <c>logging</c>).
///     The <see cref="Id" /> is the dedupe key — typically <c>{ruleId}:{scope}</c> where scope is the app,
///     the exception issue, or the health category, so the same condition can fire once per distinct subject.
///     Owned by the publishing side (inline detector / evaluator) to enforce cooldown and to detect the
///     firing → recovered transition for threshold rules.
/// </summary>
public sealed class AlertStateDocument
{
    [BsonId] public string Id { get; set; } = string.Empty;

    public string RuleId { get; set; } = string.Empty;

    /// <summary>True while the condition is currently breaching (drives one-shot recovery notifications).</summary>
    public bool Firing { get; set; }

    public DateTime LastFiredAt { get; set; }
    public DateTime LastRecoveredAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
