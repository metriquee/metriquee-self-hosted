using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

/// <summary>The OpenTelemetry spans of a trace, for the trace waterfall.</summary>
public sealed class SpanReads(MongoCollections collections)
{
    /// <summary>The most spans one trace returns; a larger trace shows its first ones by start time.</summary>
    public const int MaxSpans = 2000;

    public async Task<IReadOnlyList<SpanView>> ByTraceAsync(string appId, string traceId, CancellationToken ct)
    {
        var docs = await collections.SpanEvents
            .Find(x => x.AppId == appId && x.TraceId == traceId)
            .SortBy(x => x.Timestamp)
            .Limit(MaxSpans)
            .ToListAsync(ct);

        return docs.Select(d => new SpanView(
            d.SpanId, d.ParentSpanId, d.Name, d.Kind, d.Timestamp, d.DurationMs, d.Status, d.StatusMessage,
            d.Service, d.Scope, d.Environment, d.Release, d.Host, d.Attributes,
            d.Events?.Select(e => new SpanEventView(e.Timestamp, e.Name, e.Attributes)).ToList())).ToList();
    }
}
