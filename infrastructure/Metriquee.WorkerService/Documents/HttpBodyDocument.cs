using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

/// <summary>
///     Captured request/response bodies of one HTTP event (<c>http_bodies</c>). The _id is the same as the
///     event's _id in <c>http_events</c>; only events that carried a body get a document.
/// </summary>
public sealed class HttpBodyDocument
{
    [BsonId] public ObjectId Id { get; set; }

    public required string AppId { get; set; }

    /// <summary>When the TTL index removes the document (the app's retention); absent when kept without limit.</summary>
    [BsonIgnoreIfNull] public DateTime? ExpireAt { get; set; }
    public required DateTimeOffset Timestamp { get; set; }
    public string? Request { get; set; }
    public string? Response { get; set; }
}
