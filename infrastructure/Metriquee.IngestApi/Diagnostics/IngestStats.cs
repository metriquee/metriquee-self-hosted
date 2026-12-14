using System.Diagnostics.Metrics;
using Metriquee.Shared.Contracts;

namespace Metriquee.IngestApi.Diagnostics;

/// <summary>
///     What the ingest API took in, as .NET metrics (meter <c>Metriquee.Ingest</c>, exported at <c>/metrics</c>).
///     Requests refused before the body is read (401, 413, 415, 429) are in the ASP.NET Core request and
///     rate-limiting metrics by status code.
/// </summary>
public sealed class IngestStats : IDisposable
{
    public const string MeterName = "Metriquee.Ingest";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _batches;
    private readonly Counter<long> _events;

    public IngestStats()
    {
        _batches = _meter.CreateCounter<long>("metriquee.ingest.batches", "{batch}",
            "Batches received; outcome accepted (queued) or broker_unavailable (503, the SDK retries).");
        _events = _meter.CreateCounter<long>("metriquee.ingest.events", "{event}",
            "Events in accepted batches, by kind.");
    }

    public void Accepted(BatchLogReceived batch)
    {
        _batches.Add(1, new KeyValuePair<string, object?>("outcome", "accepted"));
        Add("http", batch.HttpEvents.Count);
        Add("exception", batch.ExceptionEvents.Count);
        Add("metrics", batch.MetricsEvents.Count);
        Add("health", batch.HealthEvents.Count);
        Add("log", batch.LogEvents.Count);
        Add("span", batch.Spans.Count);
    }

    public void BrokerUnavailable() =>
        _batches.Add(1, new KeyValuePair<string, object?>("outcome", "broker_unavailable"));

    private void Add(string kind, int count)
    {
        if (count > 0) _events.Add(count, new KeyValuePair<string, object?>("kind", kind));
    }

    public void Dispose() => _meter.Dispose();
}
