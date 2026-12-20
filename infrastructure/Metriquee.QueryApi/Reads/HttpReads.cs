using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Rollups;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

public sealed class HttpReads(MongoCollections collections, BodyStore bodies)
{
    public async Task<Paged<HttpListItem>> ListAsync(
        string appId, TimeRange range, string? path, string? route, string? method, StatusFilter? status,
        double? minDuration, Cursor? cursor, int limit, CancellationToken ct,
        string? env = null, string? release = null, string? user = null, (string Key, string Value)? tag = null)
    {
        var fb = Builders<HttpEventReadModel>.Filter;
        var filters = new List<FilterDefinition<HttpEventReadModel>>
        {
            fb.Eq(x => x.AppId, appId),
            fb.Gte(x => x.Timestamp, range.From),
            fb.Lte(x => x.Timestamp, range.To)
        };

        if (!string.IsNullOrEmpty(env)) filters.Add(fb.Eq(x => x.Environment, env));
        if (!string.IsNullOrEmpty(release)) filters.Add(fb.Eq(x => x.Release, release));
        // The path filter matches from the start ("/orders" finds "/orders/42"); the route filter is exact.
        if (!string.IsNullOrEmpty(path))
            filters.Add(fb.Regex(x => x.Path, new BsonRegularExpression("^" + System.Text.RegularExpressions.Regex.Escape(path))));
        if (!string.IsNullOrEmpty(route)) filters.Add(fb.Eq(x => x.Route, route));
        if (!string.IsNullOrEmpty(method)) filters.Add(fb.Eq(x => x.Method, method.ToUpperInvariant()));
        if (status is { } s)
            filters.Add(fb.And(fb.Gte(x => x.StatusCode, s.Min), fb.Lte(x => x.StatusCode, s.Max)));
        if (minDuration is { } md) filters.Add(fb.Gte(x => x.DurationMs, md));
        // The user filter matches the id or the email the app set (IMetriquee.SetUser), exactly.
        if (!string.IsNullOrWhiteSpace(user))
            filters.Add(fb.Or(fb.Eq("User.Id", user.Trim()), fb.Eq("User.Email", user.Trim())));
        if (tag is { } t) filters.Add(fb.Eq($"Tags.{t.Key}", t.Value));
        if (cursor is { } c)
            filters.Add(fb.Or(
                fb.Lt(x => x.Timestamp, c.Timestamp),
                fb.And(fb.Eq(x => x.Timestamp, c.Timestamp), fb.Lt(x => x.Id, c.Id))));

        var sort = Builders<HttpEventReadModel>.Sort.Descending(x => x.Timestamp).Descending(x => x.Id);
        var docs = await collections.Http.Find(fb.And(filters)).Sort(sort).Limit(limit + 1).ToListAsync(ct);

        return Pager.Build(docs, limit, Map, d => new Cursor(d.Timestamp, d.Id));
    }

    public async Task<HttpDetail?> DetailAsync(string appId, string eventId, CancellationToken ct)
    {
        if (!ObjectId.TryParse(eventId, out var oid)) return null;

        var doc = await collections.Http
            .Find(x => x.AppId == appId && x.Id == oid)
            .FirstOrDefaultAsync(ct);
        if (doc is null) return null;

        var body = await bodies.FetchAsync(appId, doc.Id, ct);

        return new HttpDetail(
            doc.Id.ToString(), doc.Timestamp, doc.Path, doc.Method, doc.StatusCode, doc.DurationMs, doc.TraceId,
            doc.Headers ?? new Dictionary<string, string?[]>(),
            doc.RequestSizeBytes, doc.ResponseSizeBytes,
            body?.Request, body?.Response,
            doc.Environment, doc.Release, doc.Host,
            doc.RequestBodyStatus, doc.ResponseBodyStatus, doc.RequestContentType, doc.ResponseContentType,
            doc.User, doc.Tags, doc.Weight);
    }

    public async Task<IReadOnlyList<HttpListItem>> ByTraceAsync(string appId, string traceId, CancellationToken ct)
    {
        var docs = await collections.Http
            .Find(x => x.AppId == appId && x.TraceId == traceId)
            .SortByDescending(x => x.Timestamp)
            .Limit(200)
            .ToListAsync(ct);

        return docs.Select(Map).ToList();
    }

    public async Task<HttpOverview> OverviewAsync(string appId, TimeRange range, CancellationToken ct,
        string? env = null, string? release = null)
    {
        var source = RollupSource.For(range);
        HttpCell? cell;
        if (source is null)
        {
            var pipeline = new[]
            {
                new BsonDocument("$match", Agg.Match(appId, range, Agg.Dimensions(env, release))),
                new BsonDocument("$group", Agg.HttpStatsGroup(BsonNull.Value))
            };
            var doc = (await collections.Http.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
                .FirstOrDefault();
            cell = doc is null ? null : HttpCell.FromRaw(doc);
        }
        else
        {
            cell = (await RollupCellsAsync(source, appId, range, BsonNull.Value, Agg.Dimensions(env, release), false, ct))
                .Values.FirstOrDefault();
        }

        if (cell is null)
            return new HttpOverview(0, 0, 0, 0, 0, new Percentiles(0, 0, 0), new StatusClasses(0, 0, 0, 0, 0));

        // Throughput: the rate over the range's last minute, and its busiest minute.
        var dimensions = Agg.Dimensions(env, release);
        var lastMinute = new TimeRange(range.To.AddMinutes(-1), range.To);
        var recent = (await collections.Http.Aggregate<BsonDocument>(new[]
        {
            new BsonDocument("$match", Agg.Match(appId, lastMinute, dimensions)),
            new BsonDocument("$group", new BsonDocument { { "_id", BsonNull.Value }, { "n", new BsonDocument("$sum", Agg.Weight) } })
        }, cancellationToken: ct).ToListAsync(ct)).FirstOrDefault()?["n"].ToDouble() ?? 0;
        var minutes = await MinuteCountsAsync(source is null, appId, range, BsonNull.Value, dimensions, ct);
        // The last 60 seconds usually straddle two calendar minutes, so on rising traffic they can hold more
        // requests than any single calendar minute; the peak shown is never below the current rate.
        var peak = Math.Max(recent, minutes.Values.SelectMany(m => m).DefaultIfEmpty(0).Max());

        var count = cell.Count;
        return new HttpOverview(
            count,
            recent / 60,
            peak / 60,
            count > 0 ? cell.Classes.FiveXx / (double)count : 0,
            count > 0 ? cell.Classes.FourXx / (double)count : 0,
            cell.Latency ?? new Percentiles(0, 0, 0),
            cell.Classes);
    }

    /// <summary>
    ///     Requests over time: one point per step bucket of the range. A bucket without requests has count 0
    ///     and no latency (null, drawn as a gap), never a latency of 0.
    /// </summary>
    public async Task<HttpSeriesResponse> SeriesAsync(string appId, TimeRange range, StepSpec step,
        string? route, string? method, CancellationToken ct, string? env = null, string? release = null)
    {
        var extra = new List<BsonElement>(Agg.Dimensions(env, release));
        if (!string.IsNullOrEmpty(route)) extra.Add(new BsonElement("Route", route));
        if (!string.IsNullOrEmpty(method)) extra.Add(new BsonElement("Method", method.ToUpperInvariant()));

        Dictionary<DateTime, HttpCell> buckets;
        var source = RollupSource.For(range, step.Size);
        if (source is null)
        {
            var pipeline = new[]
            {
                new BsonDocument("$match", Agg.Match(appId, range, extra.ToArray())),
                new BsonDocument("$group", Agg.HttpStatsGroup(step.Trunc()))
            };
            buckets = (await collections.Http.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
                .ToDictionary(b => b["_id"].ToUniversalTime(), HttpCell.FromRaw);
        }
        else
        {
            buckets = (await RollupCellsAsync(source, appId, range, step.Trunc("$T"), extra.ToArray(), false, ct))
                .ToDictionary(c => c.Key.ToUniversalTime(), c => c.Value);
        }

        var points = step.Buckets(range).Select(t =>
        {
            if (!buckets.TryGetValue(t, out var b) || b.Count == 0)
                return new HttpSeriesPoint(new DateTimeOffset(t), 0, 0, 0, null, null, null);
            return new HttpSeriesPoint(new DateTimeOffset(t), b.Count, b.Classes.FourXx, b.Classes.FiveXx,
                b.Latency?.P50, b.Latency?.P95, b.Latency?.P99);
        }).ToList();

        return new HttpSeriesResponse(step.Label, points);
    }

    public async Task<IReadOnlyList<EndpointAggregate>> EndpointsAsync(string appId, TimeRange range,
        CancellationToken ct, string? env = null, string? release = null)
    {
        var groupId = new BsonDocument { { "route", "$Route" }, { "method", "$Method" } };
        IEnumerable<KeyValuePair<BsonValue, HttpCell>> cells;
        var source = RollupSource.For(range);
        if (source is null)
        {
            var group = Agg.HttpStatsGroup(groupId);
            // $avg skips null / missing sizes, so events without a size do not pull it down.
            group.Add("avgResponseBytes", new BsonDocument("$avg", "$ResponseSizeBytes"));
            var pipeline = new[]
            {
                new BsonDocument("$match", Agg.Match(appId, range, Agg.Dimensions(env, release))),
                new BsonDocument("$group", group)
            };
            cells = (await collections.Http.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
                .Select(r => KeyValuePair.Create(r["_id"], HttpCell.FromRaw(r)));
        }
        else
        {
            cells = await RollupCellsAsync(source, appId, range, groupId, Agg.Dimensions(env, release), true, ct);
        }

        var minutes = await MinuteCountsAsync(source is null, appId, range, groupId, Agg.Dimensions(env, release), ct);
        return cells
            .OrderByDescending(c => c.Value.Count)
            .Take(500)
            .Select(c =>
            {
                var id = c.Key.AsBsonDocument;
                var cell = c.Value;
                // Average over the minutes the endpoint had traffic in, so a quiet night does not dilute it.
                double? activeRps = minutes.TryGetValue(c.Key, out var active) && active.Count > 0
                    ? active.Sum() / (active.Count * 60.0)
                    : null;
                return new EndpointAggregate(
                    id.GetValue("route", "").AsString,
                    id.GetValue("method", "").AsString,
                    cell.Count,
                    cell.Classes,
                    cell.Count > 0 ? cell.Classes.FourXx / (double)cell.Count * 100 : 0,
                    cell.Count > 0 ? cell.Classes.FiveXx / (double)cell.Count * 100 : 0,
                    cell.Latency ?? new Percentiles(0, 0, 0),
                    activeRps,
                    cell.AvgResponseBytes);
            }).ToList();
    }

    /// <summary>
    ///     Each group's request count per minute that had requests (minutes without any are absent). Read from
    ///     the requests themselves when <paramref name="raw" />, else from the minute rollups, which are kept
    ///     <see cref="HttpRollups.MinuteDays" /> days: older minutes are not counted.
    /// </summary>
    private async Task<Dictionary<BsonValue, List<double>>> MinuteCountsAsync(bool raw, string appId,
        TimeRange range, BsonValue group, BsonElement[] extra, CancellationToken ct)
    {
        BsonDocument match;
        BsonValue minute;
        BsonValue count;
        IMongoCollection<BsonDocument> collection;
        if (raw)
        {
            match = Agg.Match(appId, range, extra);
            minute = new BsonDocument("$dateTrunc", new BsonDocument { { "date", "$Timestamp" }, { "unit", "minute" } });
            count = Agg.Weight;
            collection = collections.Database.GetCollection<BsonDocument>(MongoCollections.HttpEvents);
        }
        else
        {
            var fromTicks = range.From.UtcDateTime.Ticks;
            match = new BsonDocument
            {
                { "AppId", appId },
                {
                    "T", new BsonDocument
                    {
                        { "$gte", new BsonDateTime(new DateTime(fromTicks - fromTicks % TimeSpan.TicksPerMinute, DateTimeKind.Utc)) },
                        { "$lte", new BsonDateTime(range.To.UtcDateTime) }
                    }
                }
            };
            foreach (var e in extra) match.Add(e.Name, e.Value);
            minute = "$T";
            count = "$Count";
            collection = collections.Database.GetCollection<BsonDocument>(HttpRollups.Minute);
        }

        var pipeline = new[]
        {
            new BsonDocument("$match", match),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", new BsonDocument { { "g", group }, { "m", minute } } },
                { "n", new BsonDocument("$sum", count) }
            }),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", "$_id.g" }, { "counts", new BsonDocument("$push", "$n") }
            })
        };
        return (await collection.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
            .ToDictionary(d => d["_id"], d => d["counts"].AsBsonArray.Select(n => n.ToDouble()).ToList());
    }

    /// <summary>
    ///     Counts, status classes and latency percentiles per group from the minute or hour rollups (see
    ///     <see cref="HttpRollups" />): histograms of all rollup documents in a group are merged, then read.
    /// </summary>
    private async Task<Dictionary<BsonValue, HttpCell>> RollupCellsAsync(string collection, string appId,
        TimeRange range, BsonValue group, BsonElement[] extra, bool withSizes, CancellationToken ct)
    {
        var rollups = collections.Database.GetCollection<BsonDocument>(collection);
        var unit = collection == HttpRollups.Minute ? TimeSpan.TicksPerMinute : TimeSpan.TicksPerHour;
        var fromTicks = range.From.UtcDateTime.Ticks;
        var match = new BsonDocument
        {
            { "AppId", appId },
            {
                "T", new BsonDocument
                {
                    { "$gte", new BsonDateTime(new DateTime(fromTicks - fromTicks % unit, DateTimeKind.Utc)) },
                    { "$lte", new BsonDateTime(range.To.UtcDateTime) }
                }
            }
        };
        foreach (var e in extra) match.Add(e.Name, e.Value);

        var pipeline = new[]
        {
            new BsonDocument("$match", match),
            new BsonDocument("$project", new BsonDocument
            {
                { "g", group }, { "c", "$StatusClass" }, { "h", new BsonDocument("$objectToArray", "$H") }
            }),
            new BsonDocument("$unwind", "$h"),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", new BsonDocument { { "g", "$g" }, { "c", "$c" }, { "i", "$h.k" } } },
                { "n", new BsonDocument("$sum", "$h.v") }
            }),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", "$_id.g" },
                { "cells", new BsonDocument("$push", new BsonDocument { { "c", "$_id.c" }, { "i", "$_id.i" }, { "n", "$n" } }) }
            })
        };

        var result = new Dictionary<BsonValue, HttpCell>();
        foreach (var doc in await rollups.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
        {
            var classes = new long[6];
            var histogram = new Dictionary<int, long>();
            foreach (var cell in doc["cells"].AsBsonArray.Select(c => c.AsBsonDocument))
            {
                // Sampled requests count by weight, so a sum may be fractional.
                var n = (long)Math.Round(cell["n"].ToDouble());
                classes[Math.Clamp(cell["c"].ToInt32(), 1, 5)] += n;
                var index = int.Parse(cell["i"].AsString);
                histogram[index] = histogram.GetValueOrDefault(index) + n;
            }

            var count = classes.Sum();
            Percentiles? latency = count == 0
                ? null
                : new Percentiles(LatencyHistogram.Percentile(histogram, 0.5)!.Value,
                    LatencyHistogram.Percentile(histogram, 0.95)!.Value, LatencyHistogram.Percentile(histogram, 0.99)!.Value);
            result[doc["_id"]] = new HttpCell(count,
                new StatusClasses(classes[1], classes[2], classes[3], classes[4], classes[5]), latency, null);
        }

        if (withSizes && result.Count > 0)
        {
            var sizes = new[]
            {
                new BsonDocument("$match", match),
                new BsonDocument("$group", new BsonDocument
                {
                    { "_id", group }, { "b", new BsonDocument("$sum", "$B") }, { "bn", new BsonDocument("$sum", "$BN") }
                })
            };
            foreach (var doc in await rollups.Aggregate<BsonDocument>(sizes, cancellationToken: ct).ToListAsync(ct))
                if (result.TryGetValue(doc["_id"], out var cell) && doc["bn"].ToInt64() > 0)
                    result[doc["_id"]] = cell with { AvgResponseBytes = doc["b"].ToDouble() / doc["bn"].ToInt64() };
        }

        return result;
    }

    /// <summary>One group's requests: from a raw <c>$group</c> (see <see cref="Agg.HttpStatsGroup" />) or from rollups.</summary>
    private sealed record HttpCell(long Count, StatusClasses Classes, Percentiles? Latency, double? AvgResponseBytes)
    {
        public static HttpCell FromRaw(BsonDocument doc)
        {
            var count = Agg.Rounded(doc.GetValue("count", 0));
            return new HttpCell(count, Agg.ReadStatusClasses(doc),
                count > 0 ? Agg.ReadPercentiles(doc.GetValue("p", BsonNull.Value)) : null,
                doc.GetValue("avgResponseBytes", BsonNull.Value) is { IsNumeric: true } avg ? avg.ToDouble() : null);
        }
    }

    /// <summary>
    ///     Where request statistics for a range come from: requests themselves up to an hour, minute rollups up
    ///     to two days (while they are kept), hour rollups beyond. Raw requests are kept only as long as the
    ///     app's HTTP retention, the rollups longer, and they are much cheaper to read over long ranges.
    /// </summary>
    private static class RollupSource
    {
        /// <param name="step">For a series: buckets finer than a rollup's unit cannot be read from it.</param>
        public static string? For(TimeRange range, TimeSpan? step = null)
        {
            var span = range.To - range.From;
            // A minute of slack: "the last hour" computed from two clock reads is a hair over an hour.
            if (span <= TimeSpan.FromMinutes(61) || step < TimeSpan.FromMinutes(1)) return null;
            var minutesKept = range.From >= DateTimeOffset.UtcNow.AddDays(-HttpRollups.MinuteDays);
            if (step < TimeSpan.FromHours(1)) return minutesKept ? HttpRollups.Minute : null;
            return span <= TimeSpan.FromDays(2) && minutesKept ? HttpRollups.Minute : HttpRollups.Hour;
        }
    }

    private static HttpListItem Map(HttpEventReadModel d)
    {
        return new HttpListItem(d.Id.ToString(), d.Timestamp, d.Path, d.Route, d.Method, d.StatusCode, d.DurationMs, d.TraceId,
            d.Environment, d.Release, d.User);
    }
}