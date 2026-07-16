using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     A notification destination (Mongo collection <c>alert_channels</c>, db <c>logging</c>). One row per
///     Telegram chat / webhook endpoint; rules reference channels by <see cref="Id" />. Channel types are
///     pluggable — adding a provider does not change this shape.
/// </summary>
public sealed class AlertChannelDocument
{
    [BsonId] public string Id { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty; // telegram | webhook | future…
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    public AlertChannelConfig Config { get; set; } = new();

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}
