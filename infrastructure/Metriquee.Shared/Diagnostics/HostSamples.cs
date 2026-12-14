using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Diagnostics;

/// <summary>
///     One reading of the host server (<c>host_samples</c>, every 30 s, kept 24 hours), taken by the worker
///     from the host's <c>/proc</c> and root file system mounted read-only. The id is the 30-second slot, so
///     several worker replicas write one document per slot.
/// </summary>
public sealed class HostSampleDocument
{
    [BsonId] public DateTime Timestamp { get; set; }

    /// <summary>Busy share of all host CPUs since the previous reading, 0-100.</summary>
    public double CpuPercent { get; set; }

    public int CpuCount { get; set; }
    public long MemoryTotalBytes { get; set; }
    public long MemoryUsedBytes { get; set; }
    public long DiskTotalBytes { get; set; }
    public long DiskUsedBytes { get; set; }
    public double Load1 { get; set; }
    public double Load5 { get; set; }
    public double Load15 { get; set; }
    public double UptimeSeconds { get; set; }
    public DateTime ExpireAt { get; set; }
}

public static class HostSamples
{
    public const string Collection = "host_samples";
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Keep = TimeSpan.FromHours(24);

    /// <summary>Disk use at which the System status page turns yellow and red (red also alerts).</summary>
    public const double DiskWarningPercent = 80;

    public const double DiskCriticalPercent = 90;
}
