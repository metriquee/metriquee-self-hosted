using Metriquee.Shared.Contracts;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

public sealed class HttpEventDocument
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
    public required string Path { get; set; }

    /// <summary>What the request is grouped under on Endpoints: see <c>Metriquee.Shared.Contracts.Routes</c>.</summary>
    public required string Route { get; set; }
    public required string Method { get; set; }
    public required int StatusCode { get; set; }
    public required double DurationMs { get; set; }

    /// <summary>True once the request is counted in the minute and hour rollups; a redelivered batch is not counted again.</summary>
    public bool RolledUp { get; set; }

    /// <summary>Which processing of the batch claimed the request for the rollups (see RollUpAsync).</summary>
    [MongoDB.Bson.Serialization.Attributes.BsonIgnoreIfNull]
    public MongoDB.Bson.ObjectId? RolledUpBy { get; set; }
    public required Dictionary<string, string?[]> Headers { get; set; }
    public long? RequestSizeBytes { get; set; }
    public long? ResponseSizeBytes { get; set; }

    // Body status ("full", "truncated", "binary", "too_large", "unmaskable") and media type per side.
    public string? RequestBodyStatus { get; set; }
    public string? ResponseBodyStatus { get; set; }
    public string? RequestContentType { get; set; }
    public string? ResponseContentType { get; set; }
    public required string TraceId { get; set; }

    /// <summary>The request's user and tags (SDK <c>IMetriquee.SetUser / SetTag</c>).</summary>
    [BsonIgnoreIfNull] public EventUser? User { get; set; }

    [BsonIgnoreIfNull] public Dictionary<string, string>? Tags { get; set; }

    /// <summary>How many requests this sampled one stands for (1 / sample rate); absent counts as 1.</summary>
    [BsonIgnoreIfNull] public double? Weight { get; set; }
}