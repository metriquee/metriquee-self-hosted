using Metriquee.Shared.Contracts;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

public sealed class ExceptionEventDocument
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
    public required string Type { get; set; }
    public required string Message { get; set; }
    public required string StackTrace { get; set; }
    public InnerExceptionInfo? InnerException { get; set; }
    public required string TraceId { get; set; }
    public string? Path { get; set; }
    public string? Route { get; set; }
    public string? Method { get; set; }

    /// <summary>The request's user and tags, plus the tags given to <c>CaptureException</c>.</summary>
    [BsonIgnoreIfNull] public EventUser? User { get; set; }

    [BsonIgnoreIfNull] public Dictionary<string, string>? Tags { get; set; }

    /// <summary>Sent with <c>IMetriquee.CaptureException</c> (the app handled it) rather than unhandled.</summary>
    public bool Handled { get; set; }

    /// <summary>Stable per-app grouping key (see <c>Metriquee.Shared.Exceptions.IssueKey</c>); links an
    /// occurrence to its row in <c>exception_issues</c>.</summary>
    public string? IssueKey { get; set; }

    /// <summary>
    ///     True once this occurrence has been added to its issue's <c>Count</c>. A redelivered batch finds the
    ///     occurrence already stored with this set and does not count it again.
    /// </summary>
    public bool IssueCounted { get; set; }

    /// <summary>Which processing of the batch claimed the occurrence for its issue count.</summary>
    [MongoDB.Bson.Serialization.Attributes.BsonIgnoreIfNull]
    public MongoDB.Bson.ObjectId? IssueCountedBy { get; set; }
}

public sealed class InnerExceptionInfo
{
    public required string Type { get; set; }
    public required string Message { get; set; }
    public string? StackTrace { get; set; }
    public InnerExceptionInfo? InnerException { get; set; }
}