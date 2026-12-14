using System.Security.Cryptography;
using System.Text;
using Metriquee.Shared.Retention;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.Shared.Rollups;

/// <summary>One stored request as the rollups count it.</summary>
public readonly record struct RollupInput(
    string? Environment, string? Release, string Route, string Method, int StatusCode, DateTime Timestamp,
    double DurationMs, long? ResponseSizeBytes, double Weight = 1);

/// <summary>
///     Requests pre-counted per minute and per hour, so charts and totals over long ranges do not scan every
///     request. One document per app, environment, release, route, method, status class (1–5) and bucket:
///     <c>Count</c> (a sampled request adds its weight, 1 / sample rate, so it may be fractional), a sparse latency histogram <c>H</c> ({ "bucket index": count }, see
///     <see cref="LatencyHistogram" />), and the response bytes <c>B</c> of the <c>BN</c> requests that
///     reported a size. The worker adds each request once, when it is first stored. Minute
///     rollups are kept 30 days; hourly ones as long as the app keeps requests.
/// </summary>
public static class HttpRollups
{
    public const string Minute = "http_rollups_minute";
    public const string Hour = "http_rollups_hour";
    public const int MinuteDays = 30;

    /// <summary>Upserts adding the requests to the minute and hour rollups (one per touched document).</summary>
    public static (List<WriteModel<BsonDocument>> Minute, List<WriteModel<BsonDocument>> Hour) Upserts(
        string appId, IEnumerable<RollupInput> requests, RetentionPolicy retention)
    {
        var minute = new Dictionary<string, Cell>();
        var hour = new Dictionary<string, Cell>();
        foreach (var r in requests)
        {
            Add(minute, appId, r, Truncate(r.Timestamp, TimeSpan.TicksPerMinute));
            Add(hour, appId, r, Truncate(r.Timestamp, TimeSpan.TicksPerHour));
        }

        return (
            minute.Select(c => Upsert(c.Key, c.Value, c.Value.T.AddDays(MinuteDays))).ToList(),
            hour.Select(c => Upsert(c.Key, c.Value,
                retention.DaysFor(RetentionKind.Http) is { } days ? c.Value.T.AddDays(days) : null)).ToList());
    }

    public static int StatusClass(int statusCode) => statusCode is >= 100 and < 600 ? statusCode / 100 : 5;

    private static DateTime Truncate(DateTime t, long ticks)
    {
        var utc = t.ToUniversalTime();
        return new DateTime(utc.Ticks - utc.Ticks % ticks, DateTimeKind.Utc);
    }

    private static void Add(Dictionary<string, Cell> cells, string appId, RollupInput r, DateTime t)
    {
        var cls = StatusClass(r.StatusCode);
        var key = Key(appId, r.Environment, r.Release, r.Route, r.Method, cls, t);
        if (!cells.TryGetValue(key, out var cell))
            cells[key] = cell = new Cell(appId, r.Environment, r.Release, r.Route, r.Method, cls, t);
        cell.Count += r.Weight;
        if (r.ResponseSizeBytes is { } size)
        {
            cell.Bytes += size;
            cell.Sized++;
        }

        var index = LatencyHistogram.Index(r.DurationMs);
        cell.Histogram[index] = cell.Histogram.GetValueOrDefault(index) + r.Weight;
    }

    private static string Key(string appId, string? env, string? release, string route, string method, int cls,
        DateTime t)
    {
        var raw = $"{appId}\n{env}\n{release}\n{route}\n{method}\n{cls}\n{t.Ticks}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..32].ToLowerInvariant();
    }

    private static WriteModel<BsonDocument> Upsert(string id, Cell cell, DateTime? expireAt)
    {
        var inc = new BsonDocument { { "Count", cell.Count }, { "B", cell.Bytes }, { "BN", cell.Sized } };
        foreach (var (index, count) in cell.Histogram) inc.Add($"H.{index}", count);

        var onInsert = new BsonDocument
        {
            { "AppId", cell.AppId },
            { "Environment", (BsonValue?)cell.Environment ?? BsonNull.Value },
            { "Release", (BsonValue?)cell.Release ?? BsonNull.Value },
            { "Route", cell.Route },
            { "Method", cell.Method },
            { "StatusClass", cell.StatusClass },
            { "T", cell.T }
        };
        if (expireAt is { } e) onInsert.Add(TelemetryCollections.ExpireAtField, e);

        return new UpdateOneModel<BsonDocument>(new BsonDocument("_id", id),
            new BsonDocument { { "$inc", inc }, { "$setOnInsert", onInsert } }) { IsUpsert = true };
    }

    private sealed class Cell(string appId, string? env, string? release, string route, string method, int cls, DateTime t)
    {
        public string AppId { get; } = appId;
        public string? Environment { get; } = env;
        public string? Release { get; } = release;
        public string Route { get; } = route;
        public string Method { get; } = method;
        public int StatusClass { get; } = cls;
        public DateTime T { get; } = t;
        public double Count { get; set; }
        public long Bytes { get; set; }
        public long Sized { get; set; }
        public Dictionary<int, double> Histogram { get; } = [];
    }
}
