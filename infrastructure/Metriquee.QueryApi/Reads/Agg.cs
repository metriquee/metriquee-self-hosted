using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using MongoDB.Bson;

namespace Metriquee.QueryApi.Reads;

/// <summary>
///     Builders for the raw aggregation stages shared by the overview/endpoints views. Field paths use
///     the worker's PascalCase BSON names. <c>$percentile</c> (approximate) requires MongoDB 7.0+.
/// </summary>
internal static class Agg
{
    public static BsonDocument Match(string apiKey, TimeRange range, params BsonElement[] extra)
    {
        var doc = new BsonDocument
        {
            { "ApiKey", apiKey },
            {
                "Timestamp", new BsonDocument
                {
                    { "$gte", new BsonDateTime(range.From.UtcDateTime) },
                    { "$lte", new BsonDateTime(range.To.UtcDateTime) }
                }
            }
        };
        foreach (var e in extra) doc.Add(e.Name, e.Value);
        return doc;
    }

    /// <summary>Optional Environment / Release equality terms for a <c>$match</c>, skipping blanks.</summary>
    public static BsonElement[] Dimensions(string? environment, string? release)
    {
        var elements = new List<BsonElement>(2);
        if (!string.IsNullOrEmpty(environment)) elements.Add(new BsonElement("Environment", environment));
        if (!string.IsNullOrEmpty(release)) elements.Add(new BsonElement("Release", release));
        return elements.ToArray();
    }

    /// <summary>A <c>$group</c> stage computing count, latency percentiles and status-class sums.</summary>
    public static BsonDocument HttpStatsGroup(BsonValue id)
    {
        return new BsonDocument
        {
            { "_id", id },
            { "count", new BsonDocument("$sum", 1) },
            { "p", Percentile("$DurationMs") },
            { "oneXx", ClassSum(100, 199) },
            { "twoXx", ClassSum(200, 299) },
            { "threeXx", ClassSum(300, 399) },
            { "fourXx", ClassSum(400, 499) },
            { "fiveXx", ClassSum(500, 599) }
        };
    }

    public static Percentiles ReadPercentiles(BsonValue p)
    {
        return p is BsonArray { Count: >= 3 } a
            ? new Percentiles(SafeDouble(a[0]), SafeDouble(a[1]), SafeDouble(a[2]))
            : new Percentiles(0, 0, 0);
    }

    public static StatusClasses ReadStatusClasses(BsonDocument d)
    {
        return new StatusClasses(
            d.GetValue("oneXx", 0).ToInt64(),
            d.GetValue("twoXx", 0).ToInt64(),
            d.GetValue("threeXx", 0).ToInt64(),
            d.GetValue("fourXx", 0).ToInt64(),
            d.GetValue("fiveXx", 0).ToInt64());
    }

    private static double SafeDouble(BsonValue v)
    {
        return v.IsBsonNull ? 0 : v.ToDouble();
    }

    private static BsonDocument Percentile(string field)
    {
        return new BsonDocument("$percentile", new BsonDocument
        {
            { "input", field },
            { "p", new BsonArray { 0.5, 0.95, 0.99 } },
            { "method", "approximate" }
        });
    }

    private static BsonDocument ClassSum(int lo, int hi)
    {
        return new BsonDocument("$sum",
            new BsonDocument("$cond", new BsonArray
            {
                new BsonDocument("$and", new BsonArray
                {
                    new BsonDocument("$gte", new BsonArray { "$StatusCode", lo }),
                    new BsonDocument("$lte", new BsonArray { "$StatusCode", hi })
                }),
                1,
                0
            }));
    }
}