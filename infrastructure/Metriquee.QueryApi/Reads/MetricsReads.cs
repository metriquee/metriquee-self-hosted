using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

public sealed class MetricsReads(MongoCollections collections)
{
    private static readonly string[] AllGroups = ["cpu", "memory", "gc", "threadpool", "eventloop", "rps"];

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
                { "tpWorker", new BsonDocument("$avg", "$ThreadPoolAvailableWorkerThreads") },
                { "tpIo", new BsonDocument("$avg", "$ThreadPoolAvailableIoThreads") },
                { "elMean", new BsonDocument("$avg", "$EventLoopDelayMs") },
                { "elP99", new BsonDocument("$max", "$EventLoopDelayP99Ms") }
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
                    var gc = await GcPerMinuteAsync(appId, range, step, env, release, ct);
                    series["gcGen0"] = gc[0];
                    series["gcGen1"] = gc[1];
                    series["gcGen2"] = gc[2];
                    break;
                case "threadpool":
                    series["threadpoolAvailableWorker"] = Points(buckets, "tpWorker");
                    series["threadpoolAvailableIo"] = Points(buckets, "tpIo");
                    break;
                case "eventloop":
                    series["eventLoopDelay"] = Points(buckets, "elMean");
                    series["eventLoopDelayP99"] = Points(buckets, "elP99");
                    break;
            }

        return new MetricsResponse(step.Label, series);
    }

    /// <summary>
    ///     Garbage collections per minute for generations 0, 1 and 2. The SDK reports each process's collection
    ///     counts since it started, so a bucket's collections are the growth of that count since the process's
    ///     previous bucket (within the bucket for its first one, or when the count went down: the process
    ///     restarted), summed over the processes (environment and host), divided by the bucket's minutes. A bucket
    ///     without samples has null values (a gap), and samples without the counts (other runtimes than .NET) are
    ///     left out.
    /// </summary>
    private async Task<List<SeriesPoint>[]> GcPerMinuteAsync(string appId, TimeRange range, StepSpec step,
        string? env, string? release, CancellationToken ct)
    {
        var group = new BsonDocument
        {
            { "_id", new BsonDocument { { "t", step.Trunc() }, { "e", "$Environment" }, { "h", "$Host" } } }
        };
        for (var gen = 0; gen < 3; gen++)
        {
            group.Add($"max{gen}", new BsonDocument("$max", $"$Gen{gen}Collections"));
            group.Add($"min{gen}", new BsonDocument("$min", $"$Gen{gen}Collections"));
        }

        var pipeline = new[]
        {
            new BsonDocument("$match", Agg.Match(appId, range, Agg.Dimensions(env, release))),
            new BsonDocument("$match", new BsonDocument("Gen0Collections", new BsonDocument("$ne", BsonNull.Value))),
            new BsonDocument("$group", group),
            new BsonDocument("$sort", new BsonDocument("_id.t", 1))
        };
        var rows = await collections.Database.GetCollection<BsonDocument>(MongoCollections.MetricsEvents)
            .Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct);

        var sums = new Dictionary<DateTime, double[]>();
        var previous = new Dictionary<string, double[]>(); // each process's last bucket maximum
        foreach (var row in rows)
        {
            var id = row["_id"].AsBsonDocument;
            var process = $"{id.GetValue("e", BsonNull.Value)}\n{id.GetValue("h", BsonNull.Value)}";
            var t = id["t"].ToUniversalTime();
            if (!sums.TryGetValue(t, out var sum)) sums[t] = sum = new double[3];
            var max = new double[3];
            for (var gen = 0; gen < 3; gen++)
            {
                max[gen] = row[$"max{gen}"].ToDouble();
                sum[gen] += previous.TryGetValue(process, out var before) && max[gen] >= before[gen]
                    ? max[gen] - before[gen]
                    : max[gen] - row[$"min{gen}"].ToDouble();
            }

            previous[process] = max;
        }

        var minutes = step.Size.TotalMinutes;
        var result = new[] { new List<SeriesPoint>(), new List<SeriesPoint>(), new List<SeriesPoint>() };
        foreach (var t in step.Buckets(range))
        {
            var at = new DateTimeOffset(t, TimeSpan.Zero);
            for (var gen = 0; gen < 3; gen++)
                result[gen].Add(new SeriesPoint(at, sums.TryGetValue(t, out var s) ? s[gen] / minutes : null));
        }

        return result;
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