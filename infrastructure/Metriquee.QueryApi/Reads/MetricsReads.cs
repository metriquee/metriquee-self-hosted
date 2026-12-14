using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

public sealed class MetricsReads(MongoCollections collections)
{
    private static readonly string[] AllGroups = ["cpu", "memory", "gc", "threadpool", "rps"];

    public async Task<MetricsResponse> SeriesAsync(
        string appId, TimeRange range, IReadOnlyList<string> groups, StepSpec step, CancellationToken ct,
        string? env = null, string? release = null)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", Agg.Match(appId, range, Agg.Dimensions(env, release))),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", step.Trunc() },
                { "cpu", new BsonDocument("$avg", "$CpuProcessPercent") },
                { "mem", new BsonDocument("$avg", "$WorkingSetBytes") },
                { "rps", new BsonDocument("$avg", "$RequestsPerSecond") },
                { "gen0", new BsonDocument("$max", "$Gen0Collections") },
                { "gen1", new BsonDocument("$max", "$Gen1Collections") },
                { "gen2", new BsonDocument("$max", "$Gen2Collections") },
                { "tpWorker", new BsonDocument("$avg", "$ThreadPoolAvailableWorkerThreads") },
                { "tpIo", new BsonDocument("$avg", "$ThreadPoolAvailableIoThreads") }
            }),
            new BsonDocument("$sort", new BsonDocument("_id", 1))
        };

        var buckets = await collections.Database.GetCollection<BsonDocument>(MongoCollections.MetricsEvents)
            .Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct);

        // A point for every bucket of the range; a bucket without metrics has null values (a gap, not 0).
        var byStart = buckets.ToDictionary(b => b["_id"].ToUniversalTime());
        var filled = step.Buckets(range)
            .Select(t => byStart.TryGetValue(t, out var b) ? b : new BsonDocument("_id", new BsonDateTime(t)))
            .ToList();
        buckets = filled;
        var series = new Dictionary<string, IReadOnlyList<SeriesPoint>>();
        foreach (var group in groups)
            switch (group)
            {
                case "cpu": series["cpu"] = Points(buckets, "cpu"); break;
                case "memory": series["memory"] = Points(buckets, "mem"); break;
                case "rps": series["rps"] = Points(buckets, "rps"); break;
                case "gc":
                    series["gcGen0"] = Points(buckets, "gen0");
                    series["gcGen1"] = Points(buckets, "gen1");
                    series["gcGen2"] = Points(buckets, "gen2");
                    break;
                case "threadpool":
                    series["threadpoolAvailableWorker"] = Points(buckets, "tpWorker");
                    series["threadpoolAvailableIo"] = Points(buckets, "tpIo");
                    break;
            }

        return new MetricsResponse(step.Label, series);
    }

    public async Task<ResourceSummary?> ResourcesAsync(string appId, TimeRange range, CancellationToken ct,
        string? env = null, string? release = null)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", Agg.Match(appId, range, Agg.Dimensions(env, release))),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", BsonNull.Value },
                { "cpuAvg", new BsonDocument("$avg", "$CpuProcessPercent") },
                { "cpuMax", new BsonDocument("$max", "$CpuProcessPercent") },
                { "memAvg", new BsonDocument("$avg", "$WorkingSetBytes") },
                { "memMax", new BsonDocument("$max", "$WorkingSetBytes") }
            })
        };

        var doc = (await collections.Database.GetCollection<BsonDocument>(MongoCollections.MetricsEvents)
            .Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct)).FirstOrDefault();

        if (doc is null) return null;

        return new ResourceSummary(
            NullableDouble(doc, "cpuAvg"), NullableDouble(doc, "cpuMax"),
            NullableDouble(doc, "memAvg"), NullableDouble(doc, "memMax"));
    }

    public static bool TryParseGroups(string? value, out IReadOnlyList<string> groups, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            groups = AllGroups;
            return true;
        }

        var requested = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLowerInvariant())
            .Distinct()
            .ToList();

        var invalid = requested.Where(s => !AllGroups.Contains(s)).ToList();
        if (invalid.Count > 0)
        {
            groups = [];
            error = $"Invalid series '{string.Join(",", invalid)}'; allowed: {string.Join(",", AllGroups)}.";
            return false;
        }

        groups = requested;
        return true;
    }

    private static List<SeriesPoint> Points(List<BsonDocument> buckets, string field)
    {
        return buckets.Select(b => new SeriesPoint(
            new DateTimeOffset(b["_id"].ToUniversalTime(), TimeSpan.Zero),
            NullableDouble(b, field))).ToList();
    }

    private static double? NullableDouble(BsonDocument d, string field)
    {
        return d.TryGetValue(field, out var v) && !v.IsBsonNull ? v.ToDouble() : null;
    }
}

public readonly record struct StepSpec(string Unit, int BinSize, string Label)
{
    /// <summary>The most buckets one series may have; a smaller step for the range is refused.</summary>
    public const int MaxBuckets = 2000;

    // $dateTrunc counts bins from this instant, so the buckets computed here line up with Mongo's.
    private static readonly DateTime Reference = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public TimeSpan Size => Unit switch
    {
        "second" => TimeSpan.FromSeconds(BinSize),
        "minute" => TimeSpan.FromMinutes(BinSize),
        "hour" => TimeSpan.FromHours(BinSize),
        _ => TimeSpan.FromDays(BinSize)
    };

    /// <summary>The $dateTrunc stage expression for this step.</summary>
    public BsonDocument Trunc(string field = "$Timestamp") => new("$dateTrunc", new BsonDocument
    {
        { "date", field }, { "unit", Unit }, { "binSize", BinSize }
    });

    /// <summary>Every bucket start in the range, oldest first: a series has a point for each, data or not.</summary>
    public IReadOnlyList<DateTime> Buckets(TimeRange range)
    {
        var size = Size.Ticks;
        var first = range.From.UtcDateTime.Ticks - (range.From.UtcDateTime.Ticks - Reference.Ticks) % size;
        var buckets = new List<DateTime>();
        for (var t = first; t <= range.To.UtcDateTime.Ticks && buckets.Count < MaxBuckets; t += size)
            buckets.Add(new DateTime(t, DateTimeKind.Utc));
        return buckets;
    }

    public static bool TryParse(string? value, TimeRange range, out StepSpec step, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            step = Auto(range);
            return true;
        }

        var s = value.Trim().ToLowerInvariant();
        if (s.Length < 2 || !int.TryParse(s[..^1], out var n) || n <= 0)
        {
            step = default;
            error = "Invalid 'step'; use forms like 30s, 1m, 5m, 1h, 1d.";
            return false;
        }

        var unit = s[^1] switch
        {
            's' => "second",
            'm' => "minute",
            'h' => "hour",
            'd' => "day",
            _ => null
        };

        if (unit is null)
        {
            step = default;
            error = "Invalid 'step' unit; use s, m, h, or d.";
            return false;
        }

        step = new StepSpec(unit, n, s);
        if ((range.To - range.From).Ticks / step.Size.Ticks + 1 > MaxBuckets)
        {
            error = $"'step' {s} is too small for this range: at most {MaxBuckets} points per series.";
            return false;
        }

        return true;
    }

    private static StepSpec Auto(TimeRange range)
    {
        var hours = (range.To - range.From).TotalHours;
        return hours switch
        {
            <= 2 => new StepSpec("minute", 1, "1m"),
            <= 24 => new StepSpec("minute", 5, "5m"),
            <= 24 * 7 => new StepSpec("hour", 1, "1h"),
            _ => new StepSpec("day", 1, "1d")
        };
    }
}