using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

/// <summary>One ILogger entry of an app (<c>log_events</c>).</summary>
public sealed class LogEventDocument
{
    [BsonId] public ObjectId Id { get; set; }

    public required string AppId { get; set; }

    /// <summary>When the TTL index removes the document (the app's retention); absent when kept without limit.</summary>
    [BsonIgnoreIfNull] public DateTime? ExpireAt { get; set; }
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }

    public required DateTimeOffset Timestamp { get; set; }
    public required string Level { get; set; }
    public required string Category { get; set; }
    public required string Message { get; set; }
    public string? MessageTemplate { get; set; }
    public int? EventId { get; set; }
    public string? EventName { get; set; }
    public Dictionary<string, string?>? Properties { get; set; }
    public string? ExceptionType { get; set; }
    public string? Exception { get; set; }
    public string? TraceId { get; set; }
    public string? SpanId { get; set; }
}
