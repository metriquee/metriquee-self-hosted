using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.WorkerService.Documents;

public sealed class MetricsEventDocument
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
    public double? CpuProcessPercent { get; set; }
    public long? WorkingSetBytes { get; set; }
    public long? ManagedHeapBytes { get; set; }
    public int Gen0Collections { get; set; }
    public int Gen1Collections { get; set; }
    public int Gen2Collections { get; set; }
    public int ThreadPoolAvailableWorkerThreads { get; set; }
    public int ThreadPoolAvailableIoThreads { get; set; }
    public int ThreadPoolMaxWorkerThreads { get; set; }
    public int ThreadPoolMaxIoThreads { get; set; }
    public double? RequestsPerSecond { get; set; }
}