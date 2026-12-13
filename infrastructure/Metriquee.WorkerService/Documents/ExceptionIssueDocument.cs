using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

/// <summary>
///     Persistent workflow state for an exception <em>issue</em> (all occurrences in one app with the same
///     <c>Metriquee.Shared.Exceptions.ExceptionFingerprint</c>; <see cref="Message" /> is the latest one's). The worker maintains the ingest-driven fields (<see cref="FirstSeen" />,
///     <see cref="LastSeen" />, <see cref="Count" />, regression transitions); operators set the
///     workflow fields (status / assignee / comments) through the query API. The <c>_id</c> is the
///     <c>Metriquee.Shared.Exceptions.IssueKey</c>.
///     <para>
///         The worker only ever writes this via an idempotent aggregation-pipeline upsert
///         (<c>BatchLogReceivedConsumer.UpsertIssues</c>), so this class documents the shape rather than
///         being serialized directly on the write path.
///     </para>
/// </summary>
public sealed class ExceptionIssueDocument
{
    [BsonId] public string IssueKey { get; set; } = string.Empty;

    public required string AppId { get; set; }
    public required string Type { get; set; }
    public required string Message { get; set; }

    /// <summary>open · resolved · ignored · regressed. <c>regressed</c> is set only by the worker.</summary>
    public string Status { get; set; } = "open";

    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public long Count { get; set; }

    // Workflow (operator-set via the query API).
    public string? AssigneeEmail { get; set; }
    public string? ResolvedInRelease { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTimeOffset? IgnoredUntil { get; set; }
    public string? LinkedIssueUrl { get; set; }

    // Regression (worker-set when a resolved issue recurs).
    public DateTimeOffset? RegressedAt { get; set; }
    public string? RegressedInRelease { get; set; }

    public string? UpdatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}
