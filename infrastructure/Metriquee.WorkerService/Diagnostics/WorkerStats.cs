using System.Diagnostics.Metrics;

namespace Metriquee.WorkerService.Diagnostics;

/// <summary>
///     Counters about what the worker could not store. Published as .NET metrics (meter
///     <c>Metriquee.Worker</c>) and shown by the worker's health endpoint.
/// </summary>
public sealed class WorkerStats : IDisposable
{
    public const string MeterName = "Metriquee.Worker";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _searchRejected;
    private long _searchRejectedTotal;

    public WorkerStats()
    {
        _searchRejected = _meter.CreateCounter<long>("metriquee.worker.search.rejected",
            description: "Search documents Elasticsearch rejected permanently (mapping or validation errors).");
    }

    /// <summary>Search documents Elasticsearch rejected for good since the worker started.</summary>
    public long SearchRejectedTotal => Interlocked.Read(ref _searchRejectedTotal);

    public void SearchRejected(long count)
    {
        if (count <= 0) return;
        Interlocked.Add(ref _searchRejectedTotal, count);
        _searchRejected.Add(count);
    }

    public void Dispose() => _meter.Dispose();
}
