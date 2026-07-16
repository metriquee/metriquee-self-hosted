using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     A fired (or recovered) alert and its per-channel delivery outcome (Mongo collection
///     <c>alert_history</c>, db <c>logging</c>). Written by the delivery consumer after fan-out; read by the
///     query API's <c>GET /apps/{appId}/alerts/history</c>. Always app-scoped — global rules fire once per
///     concrete app, so <see cref="AppId" /> is the app the breach belongs to.
/// </summary>
public sealed class AlertHistoryDocument
{
    [BsonId] public string Id { get; set; } = string.Empty;

    public string RuleId { get; set; } = string.Empty;
    public string RuleName { get; set; } = string.Empty;
    public string? AppId { get; set; }
    public string ConditionType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string? Observed { get; set; }
    public string? Environment { get; set; }
    public bool IsRecovery { get; set; }

    public DateTime FiredAt { get; set; }

    public List<AlertDeliveryRecord> Deliveries { get; set; } = [];
}

/// <summary>The outcome of delivering one alert to one channel.</summary>
public sealed class AlertDeliveryRecord
{
    public string ChannelId { get; set; } = string.Empty;
    public string ChannelName { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string? Error { get; set; }
}
