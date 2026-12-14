using System.Diagnostics;
using Metriquee.Shared.Hosting;
using Metriquee.Shared.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Metriquee.Shared.Diagnostics;

/// <summary>
///     What one service process says about itself at <c>/status</c> on the internal port (next to
///     <c>/metrics</c>). The Query API's System status page collects these from every service and replica.
/// </summary>
public sealed record ServiceStatusReport(
    string Service,
    string Instance,
    string Version,
    DateTimeOffset StartedAt,
    double UptimeSeconds,
    double? CpuPercent,
    long MemoryBytes,
    DateTimeOffset? LastProcessedAt);

/// <summary>Implemented by a service that processes work, so its status can say when it last did.</summary>
public interface IServiceActivity
{
    DateTimeOffset? LastProcessedAt { get; }
}

/// <summary>
///     Samples the process CPU every 10 s: the share of the CPUs the process may use (container limit
///     included), 0-100.
/// </summary>
public sealed class ProcessSampler : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    // NaN until the first sample.
    private double _cpuPercent = double.NaN;

    public double? CpuPercent => Volatile.Read(ref _cpuPercent) is var v && double.IsNaN(v) ? null : v;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var process = Process.GetCurrentProcess();
        var lastCpu = process.TotalProcessorTime;
        var lastWall = Stopwatch.GetTimestamp();
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                process.Refresh();
                var cpu = process.TotalProcessorTime;
                var wall = Stopwatch.GetElapsedTime(lastWall).TotalSeconds;
                var used = (cpu - lastCpu).TotalSeconds;
                if (wall > 0)
                    Volatile.Write(ref _cpuPercent,
                        Math.Round(Math.Clamp(used / (wall * Environment.ProcessorCount) * 100, 0, 100), 1));
                lastCpu = cpu;
                lastWall = Stopwatch.GetTimestamp();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}

public static class ServiceStatus
{
    public const string Path = "/status";

    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton<BuildInfo>();
        services.AddSingleton<ProcessSampler>();
        services.AddHostedService(sp => sp.GetRequiredService<ProcessSampler>());
    }

    public static ServiceStatusReport Build(IServiceProvider services)
    {
        var process = Process.GetCurrentProcess();
        var started = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        return new ServiceStatusReport(
            services.GetRequiredService<PlatformService>().Name,
            Environment.MachineName,
            services.GetRequiredService<BuildInfo>().Version,
            started,
            Math.Round((DateTimeOffset.UtcNow - started).TotalSeconds),
            services.GetRequiredService<ProcessSampler>().CpuPercent,
            process.WorkingSet64,
            services.GetService<IServiceActivity>()?.LastProcessedAt);
    }
}
