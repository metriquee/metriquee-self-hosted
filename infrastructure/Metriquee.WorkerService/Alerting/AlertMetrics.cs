using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Alerting;

/// <summary>
///     The window aggregations behind the threshold alert conditions, run directly against the worker's
///     Mongo (the same collections the query API reads). Field paths use the worker's PascalCase BSON names;
///     <c>$percentile</c> requires MongoDB 7.0+ (already a query-API requirement). Each call is scoped to one
///     app's ingest key and an optional environment.
/// </summary>
internal sealed class AlertMetrics(IMongoDatabase database)
{
    private const string HttpEvents = "http_events";
    private const string MetricsEvents = "metrics_events";

    /// <summary>Request count and 5xx percentage over the window.</summary>
    public async Task<(long Count, double FiveXxPercent)> ErrorRateAsync(
        string apiKey, DateTime from, DateTime to, string? env, CancellationToken ct)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", Match(apiKey, from, to, env)),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", BsonNull.Value },
                { "count", new BsonDocument("$sum", 1) },
                {
                    "fiveXx", new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$and", new BsonArray
                        {
                            new BsonDocument("$gte", new BsonArray { "$StatusCode", 500 }),
                            new BsonDocument("$lte", new BsonArray { "$StatusCode", 599 })
                        }),
                        1, 0
                    }))
                }
            })
        };

        var doc = await FirstAsync(HttpEvents, pipeline, ct);
        if (doc is null) return (0, 0);

        var count = doc.GetValue("count", 0).ToInt64();
        var fiveXx = doc.GetValue("fiveXx", 0).ToInt64();
        return (count, count > 0 ? fiveXx / (double)count * 100 : 0);
    }

    /// <summary>Approximate p95 of <c>DurationMs</c> over the window; null when there are no requests.</summary>
    public async Task<double?> LatencyP95Async(
        string apiKey, DateTime from, DateTime to, string? env, CancellationToken ct)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", Match(apiKey, from, to, env)),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", BsonNull.Value },
                {
                    "p", new BsonDocument("$percentile", new BsonDocument
                    {
                        { "input", "$DurationMs" },
                        { "p", new BsonArray { 0.95 } },
                        { "method", "approximate" }
                    })
                }
            })
        };

        var doc = await FirstAsync(HttpEvents, pipeline, ct);
        return doc?.GetValue("p", BsonNull.Value) is BsonArray { Count: >= 1 } a && !a[0].IsBsonNull
            ? a[0].ToDouble()
            : null;
    }

    public Task<double?> CpuAvgAsync(string apiKey, DateTime from, DateTime to, string? env, CancellationToken ct) =>
        AvgAsync("$CpuProcessPercent", apiKey, from, to, env, ct);

    public Task<double?> MemoryAvgAsync(string apiKey, DateTime from, DateTime to, string? env, CancellationToken ct) =>
        AvgAsync("$WorkingSetBytes", apiKey, from, to, env, ct);

    /// <summary>Number of metric samples in the window — the heartbeat behind the <c>no-data</c> condition.</summary>
    public Task<long> MetricsCountAsync(string apiKey, DateTime from, DateTime to, string? env, CancellationToken ct) =>
        Coll(MetricsEvents).CountDocumentsAsync(Match(apiKey, from, to, env), cancellationToken: ct);

    private async Task<double?> AvgAsync(
        string field, string apiKey, DateTime from, DateTime to, string? env, CancellationToken ct)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", Match(apiKey, from, to, env)),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", BsonNull.Value },
                { "v", new BsonDocument("$avg", field) }
            })
        };

        var doc = await FirstAsync(MetricsEvents, pipeline, ct);
        var v = doc?.GetValue("v", BsonNull.Value) ?? BsonNull.Value;
        return v.IsBsonNull ? null : v.ToDouble();
    }

    private async Task<BsonDocument?> FirstAsync(string collection, BsonDocument[] pipeline, CancellationToken ct) =>
        (await Coll(collection).Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
        .FirstOrDefault();

    private static BsonDocument Match(string apiKey, DateTime from, DateTime to, string? env)
    {
        var doc = new BsonDocument
        {
            { "ApiKey", apiKey },
            {
                "Timestamp", new BsonDocument
                {
                    { "$gte", new BsonDateTime(from) },
                    { "$lte", new BsonDateTime(to) }
                }
            }
        };
        if (!string.IsNullOrEmpty(env)) doc.Add("Environment", env);
        return doc;
    }

    private IMongoCollection<BsonDocument> Coll(string name) => database.GetCollection<BsonDocument>(name);
}
