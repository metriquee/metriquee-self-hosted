using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

public sealed class HealthEventDocument
{
    [BsonId] public ObjectId Id { get; set; }

    public required string AppId { get; set; }

    /// <summary>When the TTL index removes the document (the app's retention); absent when kept without limit.</summary>
    [BsonIgnoreIfNull] public DateTime? ExpireAt { get; set; }

    // Process-wide resource tags from the agent batch (null for older agents).
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }

    public required DateTimeOffset Timestamp { get; set; }
    public required string Category { get; set; }
    public required string Status { get; set; }
    public required Dictionary<string, HealthEntryInfo> Entries { get; set; }
}

public sealed class HealthEntryInfo
{
    public required string Status { get; set; }
    public string? Description { get; set; }
    public string? ExceptionMessage { get; set; }
    public Dictionary<string, object?>? Data { get; set; }
    public TimeSpan Duration { get; set; }

    // Custom-check metadata: how often the check runs and when it last ran.
    public int? IntervalSeconds { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
}