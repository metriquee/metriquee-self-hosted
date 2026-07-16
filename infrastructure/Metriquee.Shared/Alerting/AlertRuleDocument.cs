using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     An alert rule (Mongo collection <c>alert_rules</c>, db <c>logging</c>). Binds a condition to one or
///     more channels for a given app (or all apps via <see cref="GlobalAppId" />). Evaluation/firing is M5;
///     this is the persisted definition the evaluator and inline detectors load.
/// </summary>
public sealed class AlertRuleDocument
{
    /// <summary>Sentinel <see cref="AppId" /> value meaning "applies to every app".</summary>
    public const string GlobalAppId = "*";

    [BsonId] public string Id { get; set; } = string.Empty;

    public string AppId { get; set; } = GlobalAppId;
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    public string ConditionType { get; set; } = string.Empty; // see AlertConditions
    public double? Threshold { get; set; }                     // threshold conditions only
    public int? WindowSeconds { get; set; }                    // threshold conditions only

    public string? EnvironmentFilter { get; set; }            // e.g. "prod" — only fire for this env
    public string Severity { get; set; } = AlertSeverities.Warning;

    public List<string> ChannelIds { get; set; } = [];
    public int CooldownSeconds { get; set; } = 300;

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}
