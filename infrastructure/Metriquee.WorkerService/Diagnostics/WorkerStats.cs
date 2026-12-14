using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Diagnostics;

namespace Metriquee.WorkerService.Diagnostics;

/// <summary>
///     What the worker does, as .NET metrics (meter <c>Metriquee.Worker</c>, exported at <c>/metrics</c>):
///     batches and events stored, how long a batch and each Mongo and Elasticsearch write take, how far behind
///     ingest the worker is, queue depths, events SDKs dropped and search documents Elasticsearch rejected.
///     The rejected count also feeds the worker's health endpoint.
/// </summary>
public sealed class WorkerStats : IServiceActivity, IDisposable
{
    public const string MeterName = "Metriquee.Worker";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _batches;
    private readonly Counter<long> _events;
    private readonly Histogram<double> _batchDuration;
    private readonly Histogram<double> _lag;
    private readonly Histogram<double> _mongoWrite;
    private readonly Histogram<double> _searchWrite;
    private readonly Counter<long> _sdkDropped;
    private readonly Counter<long> _searchRejected;
    private readonly ConcurrentDictionary<string, long> _queueMessages = new();
    private long _searchRejectedTotal;
    private long _lastStoredTicks;

    public WorkerStats()
    {
        _batches = _meter.CreateCounter<long>("metriquee.worker.batches", "{batch}",
            "Batches handled; outcome stored, failed (returned to the queue), dead_lettered (unparseable) or skipped (app deleted).");
        _events = _meter.CreateCounter<long>("metriquee.worker.events", "{event}", "Events in stored batches, by kind.");
        _batchDuration = _meter.CreateHistogram<double>("metriquee.worker.batch.duration", "s",
            "Time to store one batch (Mongo and Elasticsearch).");
        _lag = _meter.CreateHistogram<double>("metriquee.worker.batch.lag", "s",
            "From the ingest API accepting a batch to the worker having stored it (queue wait included).");
        _mongoWrite = _meter.CreateHistogram<double>("metriquee.worker.mongo.write.duration", "s",
            "One Mongo insert of a batch's documents, by collection.");
        _searchWrite = _meter.CreateHistogram<double>("metriquee.worker.search.write.duration", "s",
            "One Elasticsearch bulk request.");
        _sdkDropped = _meter.CreateCounter<long>("metriquee.worker.sdk.dropped_events", "{event}",
            "Events app SDKs reported dropping because their queue was full while the platform was unreachable.");
        _searchRejected = _meter.CreateCounter<long>("metriquee.worker.search.rejected", "{document}",
            "Search documents Elasticsearch rejected permanently (mapping or validation errors).");
        _meter.CreateObservableGauge("metriquee.worker.queue.messages",
            () => _queueMessages.Select(q => new Measurement<long>(q.Value, new KeyValuePair<string, object?>("queue", q.Key))),
            "{message}", "Messages waiting in each work and dead-letter queue (sampled every 15 s).");
    }

    /// <summary>Search documents Elasticsearch rejected for good since the worker started.</summary>
    public long SearchRejectedTotal => Interlocked.Read(ref _searchRejectedTotal);

    /// <summary>When this worker last stored a batch; shown on the System status page.</summary>
    public DateTimeOffset? LastProcessedAt =>
        Interlocked.Read(ref _lastStoredTicks) is var ticks and > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    public void SearchRejected(long count)
    {
        if (count <= 0) return;
        Interlocked.Add(ref _searchRejectedTotal, count);
        _searchRejected.Add(count);
    }

    public void BatchStored(BatchLogReceived batch, TimeSpan duration)
    {
        Batch("stored");
        Interlocked.Exchange(ref _lastStoredTicks, DateTimeOffset.UtcNow.UtcTicks);
        _batchDuration.Record(duration.TotalSeconds);
        _lag.Record(Math.Max(0, (DateTimeOffset.UtcNow - batch.ReceivedAt).TotalSeconds));
        Events("http", batch.HttpEvents.Count);
        Events("exception", batch.ExceptionEvents.Count);
        Events("metrics", batch.MetricsEvents.Count);
        Events("health", batch.HealthEvents.Count);
        Events("log", batch.LogEvents.Count);
        Events("span", batch.Spans.Count);
        if (batch.DroppedEvents is > 0) _sdkDropped.Add(batch.DroppedEvents.Value);
    }

    public void Batch(string outcome) => _batches.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void MongoWrite(string collection, long startTimestamp) =>
        _mongoWrite.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds,
            new KeyValuePair<string, object?>("collection", collection));

    public void SearchWrite(long startTimestamp) => _searchWrite.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds);

    public void QueueMessages(string queue, long messages) => _queueMessages[queue] = messages;

    private void Events(string kind, int count)
    {
        if (count > 0) _events.Add(count, new KeyValuePair<string, object?>("kind", kind));
    }

    public void Dispose() => _meter.Dispose();
}
