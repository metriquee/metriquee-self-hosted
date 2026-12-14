using Metriquee.Shared.Contracts;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.Options;

namespace Metriquee.QueryApi.Storage;

// Read-side projections of the documents written by Metriquee.WorkerService. Field names match the
// worker's PascalCase BSON (no camelCase convention is registered on either side). These are
// deliberately separate from the worker's write models to keep the two services decoupled.

[BsonIgnoreExtraElements]
public sealed class HttpEventReadModel
{
    [BsonId] public ObjectId Id { get; set; }
    public string AppId { get; set; } = "";
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Path { get; set; } = "";
    public string Route { get; set; } = "";
    public string Method { get; set; } = "";
    public int StatusCode { get; set; }
    public double DurationMs { get; set; }
    public Dictionary<string, string?[]>? Headers { get; set; }
    public long? RequestSizeBytes { get; set; }
    public long? ResponseSizeBytes { get; set; }
    public string? RequestBodyStatus { get; set; }
    public string? ResponseBodyStatus { get; set; }
    public string? RequestContentType { get; set; }
    public string? ResponseContentType { get; set; }
    public string TraceId { get; set; } = "";
    public EventUser? User { get; set; }
    public Dictionary<string, string>? Tags { get; set; }
    public double? Weight { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class ExceptionEventReadModel
{
    [BsonId] public ObjectId Id { get; set; }
    public string AppId { get; set; } = "";
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Type { get; set; } = "";
    public string Message { get; set; } = "";
    public string StackTrace { get; set; } = "";
    public InnerExceptionReadModel? InnerException { get; set; }
    public string TraceId { get; set; } = "";
    public string? Path { get; set; }
    public string? Route { get; set; }
    public string? Method { get; set; }
    public string? IssueKey { get; set; }
    public EventUser? User { get; set; }
    public Dictionary<string, string>? Tags { get; set; }
    public bool Handled { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class ExceptionIssueReadModel
{
    [BsonId] public string IssueKey { get; set; } = "";
    public string AppId { get; set; } = "";
    public string Type { get; set; } = "";
    public string Message { get; set; } = "";
    public string Status { get; set; } = "open";
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public long Count { get; set; }
    public string? AssigneeEmail { get; set; }
    public string? ResolvedInRelease { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTimeOffset? IgnoredUntil { get; set; }
    public string? LinkedIssueUrl { get; set; }
    public DateTimeOffset? RegressedAt { get; set; }
    public string? RegressedInRelease { get; set; }
    public List<IssueCommentReadModel>? Comments { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class IssueCommentReadModel
{
    public string Author { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class InnerExceptionReadModel
{
    public string Type { get; set; } = "";
    public string Message { get; set; } = "";
    public string? StackTrace { get; set; }
    public InnerExceptionReadModel? InnerException { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class HealthEventReadModel
{
    [BsonId] public ObjectId Id { get; set; }
    public string AppId { get; set; } = "";
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Category { get; set; } = "";
    public string Status { get; set; } = "";
    public Dictionary<string, HealthEntryReadModel>? Entries { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class HealthEntryReadModel
{
    public string Status { get; set; } = "";
    public string? Description { get; set; }
    public string? ExceptionMessage { get; set; }
    public Dictionary<string, object?>? Data { get; set; }
    public TimeSpan Duration { get; set; }
    public int? IntervalSeconds { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
}
[BsonIgnoreExtraElements]
public sealed class LogEventReadModel
{
    [BsonId] public ObjectId Id { get; set; }
    public string AppId { get; set; } = "";
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Level { get; set; } = "";
    public string Category { get; set; } = "";
    public string Message { get; set; } = "";
    public string? MessageTemplate { get; set; }
    public int? EventId { get; set; }
    public string? EventName { get; set; }
    public Dictionary<string, string?>? Properties { get; set; }
    public string? ExceptionType { get; set; }
    public string? Exception { get; set; }
    public string? TraceId { get; set; }
    public string? SpanId { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class SpanReadModel
{
    [BsonId] public ObjectId Id { get; set; }
    public string AppId { get; set; } = "";
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }
    public string TraceId { get; set; } = "";
    public string SpanId { get; set; } = "";
    public string? ParentSpanId { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public DateTimeOffset Timestamp { get; set; }
    public double DurationMs { get; set; }
    public string Status { get; set; } = "";
    public string? StatusMessage { get; set; }
    public string? Service { get; set; }
    public string? Scope { get; set; }

    [BsonDictionaryOptions(DictionaryRepresentation.ArrayOfDocuments)]
    public Dictionary<string, string>? Attributes { get; set; }

    public List<SpanEventReadModel>? Events { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class SpanEventReadModel
{
    public DateTimeOffset Timestamp { get; set; }
    public string Name { get; set; } = "";

    [BsonDictionaryOptions(DictionaryRepresentation.ArrayOfDocuments)]
    public Dictionary<string, string>? Attributes { get; set; }
}
