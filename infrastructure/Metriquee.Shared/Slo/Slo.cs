using Metriquee.Shared.Rollups;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.Shared.Slo;

public static class SloKinds
{
    /// <summary>Share of requests that did not fail with a 5xx.</summary>
    public const string Availability = "availability";

    /// <summary>Share of requests faster than <see cref="SloDocument.LatencyMs" />.</summary>
    public const string Latency = "latency";

    public static bool IsValid(string? kind) => kind is Availability or Latency;
}

/// <summary>
///     A service level objective over an app's own requests (<c>slos</c>): e.g. 99.9 % of requests without a 5xx, or
///     99 % faster than 300 ms, over a rolling 7–30 days. Computed from the minute rollups (kept 30 days), so sampled
///     requests count by their weight; latency is judged by rollup bucket (within about 7 %).
/// </summary>
public sealed class SloDocument
{
    public static readonly int[] AllowedWindowDays = [7, 14, 28, 30];

    [BsonId] public string Id { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = SloKinds.Availability;

    /// <summary>The target share of good requests, in percent (e.g. 99.9).</summary>
    public double ObjectivePercent { get; set; } = 99.9;

    /// <summary>Latency SLOs: a request is good when it is at most this fast.</summary>
    public int? LatencyMs { get; set; }

    public int WindowDays { get; set; } = 30;

    /// <summary>Optional filters: one route (and method) or one environment; null counts every request.</summary>
    public string? Route { get; set; }

    public string? Method { get; set; }
    public string? Environment { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>Good and total (weighted) requests in one period.</summary>
public readonly record struct SloCounts(DateTime T, double Total, double Bad)
{
    public double Good => Total - Bad;
}

public sealed class SloStore(IMongoDatabase database)
{
    public const string CollectionName = "slos";

    private readonly IMongoCollection<SloDocument> _collection = database.GetCollection<SloDocument>(CollectionName);
    private readonly IMongoCollection<BsonDocument> _minutes = database.GetCollection<BsonDocument>(HttpRollups.Minute);

    public async Task<IReadOnlyList<SloDocument>> ListAsync(string appId, CancellationToken ct) =>
        await _collection.Find(s => s.AppId == appId).SortBy(s => s.Name).ToListAsync(ct);

    public async Task<IReadOnlyList<SloDocument>> ListAllAsync(CancellationToken ct) =>
        await _collection.Find(FilterDefinition<SloDocument>.Empty).ToListAsync(ct);

    public async Task<SloDocument?> GetAsync(string appId, string id, CancellationToken ct) =>
        await _collection.Find(s => s.Id == id && s.AppId == appId).FirstOrDefaultAsync(ct);

    public Task CreateAsync(SloDocument slo, CancellationToken ct) =>
        _collection.InsertOneAsync(slo, cancellationToken: ct);

    public async Task<bool> ReplaceAsync(SloDocument slo, CancellationToken ct) =>
        (await _collection.ReplaceOneAsync(s => s.Id == slo.Id && s.AppId == slo.AppId, slo, cancellationToken: ct))
        .MatchedCount > 0;

    public async Task<bool> DeleteAsync(string appId, string id, CancellationToken ct) =>
        (await _collection.DeleteOneAsync(s => s.Id == id && s.AppId == appId, ct)).DeletedCount > 0;

    /// <summary>
    ///     Good and bad requests from <paramref name="from" /> to <paramref name="to" />, in periods of
    ///     <paramref name="unit" /> ("minute", "hour" or "day"), oldest first. Periods without requests are left out.
    /// </summary>
    public async Task<IReadOnlyList<SloCounts>> CountsAsync(SloDocument slo, DateTime from, DateTime to, string unit,
        CancellationToken ct)
    {
        var match = new BsonDocument
        {
            { "AppId", slo.AppId },
            { "T", new BsonDocument { { "$gte", from }, { "$lt", to } } }
        };
        if (!string.IsNullOrEmpty(slo.Environment)) match.Add("Environment", slo.Environment);
        if (!string.IsNullOrEmpty(slo.Route)) match.Add("Route", slo.Route);
        if (!string.IsNullOrEmpty(slo.Method)) match.Add("Method", slo.Method);

        var rows = await _minutes.Aggregate()
            .Match(match)
            .Group(new BsonDocument
            {
                { "_id", new BsonDocument("$dateTrunc", new BsonDocument { { "date", "$T" }, { "unit", unit } }) },
                { "total", new BsonDocument("$sum", "$Count") },
                { "bad", new BsonDocument("$sum", BadExpression(slo)) }
            })
            .Sort(new BsonDocument("_id", 1))
            .ToListAsync(ct);
        return rows.Select(r => new SloCounts(r["_id"].ToUniversalTime(), r["total"].ToDouble(), r["bad"].ToDouble()))
            .ToList();
    }

    /// <summary>The bad requests of one rollup: its count when 5xx, or the histogram buckets above the limit.</summary>
    private static BsonValue BadExpression(SloDocument slo)
    {
        if (slo.Kind == SloKinds.Availability)
            return new BsonDocument("$cond", new BsonArray
                { new BsonDocument("$eq", new BsonArray { "$StatusClass", 5 }), "$Count", 0 });

        var limit = LatencyHistogram.Index(slo.LatencyMs ?? 0);
        return new BsonDocument("$reduce", new BsonDocument
        {
            { "input", new BsonDocument("$objectToArray", new BsonDocument("$ifNull", new BsonArray { "$H", new BsonDocument() })) },
            { "initialValue", 0 },
            {
                "in", new BsonDocument("$add", new BsonArray
                {
                    "$$value",
                    new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$gt", new BsonArray { new BsonDocument("$toInt", "$$this.k"), limit }),
                        "$$this.v", 0
                    })
                })
            }
        });
    }

    public static async Task EnsureIndexesAsync(IMongoDatabase database, CancellationToken ct) =>
        await database.GetCollection<SloDocument>(CollectionName).Indexes.CreateOneAsync(
            new CreateIndexModel<SloDocument>(Builders<SloDocument>.IndexKeys.Ascending(s => s.AppId)),
            cancellationToken: ct);
}

/// <summary>The arithmetic of an SLO: compliance, error budget and burn rate.</summary>
public static class SloMath
{
    /// <summary>The share of requests the objective allows to be bad (0.001 for 99.9 %).</summary>
    public static double AllowedBadShare(SloDocument slo) => Math.Max(1e-9, 1 - slo.ObjectivePercent / 100);

    /// <summary>Percent of good requests; null without requests.</summary>
    public static double? CompliancePercent(double total, double bad) => total <= 0 ? null : (total - bad) * 100 / total;

    /// <summary>
    ///     Percent of the error budget left: 100 with no bad requests, 0 when exactly the allowed share is bad,
    ///     negative past it. Null without requests.
    /// </summary>
    public static double? BudgetRemainingPercent(SloDocument slo, double total, double bad) =>
        total <= 0 ? null : (1 - bad / total / AllowedBadShare(slo)) * 100;

    /// <summary>How fast the budget is spent: 1 spends exactly the budget over the window. Null without requests.</summary>
    public static double? BurnRate(SloDocument slo, double total, double bad) =>
        total <= 0 ? null : bad / total / AllowedBadShare(slo);
}
