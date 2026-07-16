using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

public sealed class HttpEventDocument
{
    [BsonId] public ObjectId Id { get; set; }

    public required string ApiKey { get; set; }

    // Process-wide resource tags from the agent batch (null for older agents).
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }

    public required DateTimeOffset Timestamp { get; set; }
    public required string Path { get; set; }
    public required string Method { get; set; }
    public required int StatusCode { get; set; }
    public required long DurationMs { get; set; }
    public required Dictionary<string, string?[]> Headers { get; set; }
    public long? RequestSizeBytes { get; set; }
    public long? ResponseSizeBytes { get; set; }
    public required string TraceId { get; set; }

    /// <summary>MinIO object key for request body, null if no body was captured.</summary>
    public string? RequestBodyKey { get; set; }

    /// <summary>MinIO object key for response body, null if no body was captured.</summary>
    public string? ResponseBodyKey { get; set; }
}