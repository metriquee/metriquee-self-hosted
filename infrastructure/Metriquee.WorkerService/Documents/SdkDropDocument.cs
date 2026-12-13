using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

/// <summary>
///     Events an app's SDK dropped because its queue was full, as reported with one batch. One document per
///     reporting batch, so a redelivered or resent batch counts once (same _id).
/// </summary>
public sealed class SdkDropDocument
{
    [BsonId] public ObjectId Id { get; set; }

    public required string AppId { get; set; }

    /// <summary>When the TTL index removes the document (the app's retention); absent when kept without limit.</summary>
    [BsonIgnoreIfNull] public DateTime? ExpireAt { get; set; }
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }

    /// <summary>When the reporting batch was flushed.</summary>
    public required DateTimeOffset Timestamp { get; set; }

    public required long Dropped { get; set; }
}
