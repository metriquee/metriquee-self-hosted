using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.Options;

namespace Metriquee.WorkerService.Documents;

/// <summary>
///     One OpenTelemetry span of an app (<c>spans</c>), kept under the app's request retention. Attribute names
///     contain dots, so attributes are stored as an array of <c>{ k, v }</c> documents.
/// </summary>
public sealed class SpanDocument
{
    [BsonId] public ObjectId Id { get; set; }

    public required string AppId { get; set; }

    /// <summary>When the TTL index removes the document (the app's retention); absent when kept without limit.</summary>
    [BsonIgnoreIfNull] public DateTime? ExpireAt { get; set; }
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }

    public required string TraceId { get; set; }
    public required string SpanId { get; set; }
    [BsonIgnoreIfNull] public string? ParentSpanId { get; set; }
    public required string Name { get; set; }
    public required string Kind { get; set; }

    /// <summary>The span's start.</summary>
    public required DateTimeOffset Timestamp { get; set; }

    public required double DurationMs { get; set; }
    public required string Status { get; set; }
    [BsonIgnoreIfNull] public string? StatusMessage { get; set; }
    [BsonIgnoreIfNull] public string? Service { get; set; }
    [BsonIgnoreIfNull] public string? Scope { get; set; }

    [BsonIgnoreIfNull]
    [BsonDictionaryOptions(DictionaryRepresentation.ArrayOfDocuments)]
    public Dictionary<string, string>? Attributes { get; set; }

    [BsonIgnoreIfNull] public List<SpanEventDocument>? Events { get; set; }
}

public sealed class SpanEventDocument
{
    public required DateTimeOffset Timestamp { get; set; }
    public required string Name { get; set; }

    [BsonIgnoreIfNull]
    [BsonDictionaryOptions(DictionaryRepresentation.ArrayOfDocuments)]
    public Dictionary<string, string>? Attributes { get; set; }
}
