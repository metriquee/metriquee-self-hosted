using System.Globalization;
using Metriquee.Shared.Diagnostics;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Diagnostics;

/// <summary>Where the host's <c>/proc</c> and root file system are mounted (read-only) in the worker.</summary>
public sealed class HostSettings
{
    public const string SectionName = "Host";
    public string ProcPath { get; set; } = "/host/proc";
    public string RootPath { get; set; } = "/host/root";
}

/// <summary>Raw numbers read from the host's <c>/proc</c> files.</summary>
public sealed record HostReading(
    long CpuBusyTicks,
    long CpuTotalTicks,
    int CpuCount,
    long MemoryTotalBytes,
    long MemoryAvailableBytes,
    double Load1,
    double Load5,
    double Load15,
    double UptimeSeconds);

/// <summary>Parses the host's <c>/proc/stat</c>, <c>/proc/meminfo</c>, <c>/proc/loadavg</c> and <c>/proc/uptime</c>.</summary>
public static class HostProc
{
    public static HostReading Read(string procPath)
    {
        var (busy, total, cpus) = ParseStat(File.ReadAllText(Path.Combine(procPath, "stat")));
        var (memTotal, memAvailable) = ParseMeminfo(File.ReadAllText(Path.Combine(procPath, "meminfo")));
        var load = File.ReadAllText(Path.Combine(procPath, "loadavg")).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var uptime = File.ReadAllText(Path.Combine(procPath, "uptime")).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new HostReading(busy, total, cpus, memTotal, memAvailable,
            Number(load[0]), Number(load[1]), Number(load[2]), Number(uptime[0]));
    }

    /// <summary>The aggregate <c>cpu</c> line: busy = all ticks but idle and iowait. Counts the <c>cpuN</c> lines.</summary>
    public static (long Busy, long Total, int Cpus) ParseStat(string stat)
    {
        long busy = 0, total = 0;
        var cpus = 0;
        foreach (var line in stat.Split('\n'))
        {
            if (line.StartsWith("cpu ", StringComparison.Ordinal))
            {
                var ticks = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                    .Select(t => long.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                // user nice system idle iowait irq softirq steal [guest guest_nice, already in user and nice]
                total = ticks.Take(8).Sum();
                busy = total - ticks[3] - (ticks.Length > 4 ? ticks[4] : 0);
            }
            else if (line.StartsWith("cpu", StringComparison.Ordinal) && line.Length > 3 && char.IsDigit(line[3]))
            {
                cpus++;
            }
        }

        return (busy, total, Math.Max(cpus, 1));
    }

    public static (long Total, long Available) ParseMeminfo(string meminfo)
    {
        long total = 0, available = 0;
        foreach (var line in meminfo.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var bytes = long.Parse(parts[1], CultureInfo.InvariantCulture) * 1024; // values are in kB
            if (parts[0] == "MemTotal:") total = bytes;
            else if (parts[0] == "MemAvailable:") available = bytes;
        }

        return (total, available);
    }

    /// <summary>Busy share of the CPUs between two readings, 0-100.</summary>
    public static double CpuPercent(HostReading previous, HostReading current)
    {
        var total = current.CpuTotalTicks - previous.CpuTotalTicks;
        return total <= 0
            ? 0
            : Math.Round(Math.Clamp((current.CpuBusyTicks - previous.CpuBusyTicks) * 100.0 / total, 0, 100), 1);
    }

    private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);
}

/// <summary>
///     Every 30 s, records the host server's CPU, memory, root disk, load and uptime to <c>host_samples</c>
///     (24-hour TTL) for the System status page. Needs the host's <c>/proc</c> and <c>/</c> mounted read-only
///     (see docker-compose.yml); without them it logs once and stops. No Docker socket is used.
/// </summary>
public sealed class HostSampler(IMongoDatabase database, IOptions<HostSettings> options, ILogger<HostSampler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!File.Exists(Path.Combine(settings.ProcPath, "stat")) || !Directory.Exists(settings.RootPath))
        {
            logger.LogInformation(
                "Host metrics off: {ProcPath} or {RootPath} is not mounted (System status shows no host data)",
                settings.ProcPath, settings.RootPath);
            return;
        }

        var collection = database.GetCollection<HostSampleDocument>(HostSamples.Collection);
        try
        {
            await collection.Indexes.CreateOneAsync(new CreateIndexModel<HostSampleDocument>(
                Builders<HostSampleDocument>.IndexKeys.Ascending(d => d.ExpireAt),
                new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }), cancellationToken: stoppingToken);

            var previous = HostProc.Read(settings.ProcPath);
            using var timer = new PeriodicTimer(HostSamples.Interval);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                try
                {
                    var current = HostProc.Read(settings.ProcPath);
                    var sample = Sample(previous, current, new DriveInfo(settings.RootPath), DateTime.UtcNow);
                    previous = current;
                    await collection.ReplaceOneAsync(d => d.Timestamp == sample.Timestamp, sample,
                        new ReplaceOptions { IsUpsert = true }, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Host sample not recorded: {Reason}", ex.Message);
                }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public static HostSampleDocument Sample(HostReading previous, HostReading current, DriveInfo disk, DateTime now)
    {
        var slot = new DateTime(now.Ticks - now.Ticks % HostSamples.Interval.Ticks, DateTimeKind.Utc);
        return new HostSampleDocument
        {
            Timestamp = slot,
            CpuPercent = HostProc.CpuPercent(previous, current),
            CpuCount = current.CpuCount,
            MemoryTotalBytes = current.MemoryTotalBytes,
            MemoryUsedBytes = current.MemoryTotalBytes - current.MemoryAvailableBytes,
            DiskTotalBytes = disk.TotalSize,
            DiskUsedBytes = disk.TotalSize - disk.TotalFreeSpace,
            Load1 = current.Load1,
            Load5 = current.Load5,
            Load15 = current.Load15,
            UptimeSeconds = current.UptimeSeconds,
            ExpireAt = slot + HostSamples.Keep
        };
    }
}
