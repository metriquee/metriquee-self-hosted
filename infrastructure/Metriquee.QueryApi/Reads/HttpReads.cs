using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

public sealed class HttpReads(MongoCollections collections, BodyStore bodies)
{
    public async Task<Paged<HttpListItem>> ListAsync(
        string appId, TimeRange range, string? path, string? route, string? method, StatusFilter? status,
        double? minDuration, Cursor? cursor, int limit, CancellationToken ct,
        string? env = null, string? release = null)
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
            doc.RequestBodyStatus, doc.ResponseBodyStatus, doc.RequestContentType, doc.ResponseContentType);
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
        var pipeline = new[]
        {
            new BsonDocument("$match", Agg.Match(appId, range, Agg.Dimensions(env, release))),
            new BsonDocument("$group", Agg.HttpStatsGroup(BsonNull.Value))
        };

        var doc = (await collections.Http.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
            .FirstOrDefault();

        if (doc is null)
            return new HttpOverview(0, 0, 0, 0, new Percentiles(0, 0, 0), new StatusClasses(0, 0, 0, 0, 0));

        var count = doc.GetValue("count", 0).ToInt64();
        var classes = Agg.ReadStatusClasses(doc);
        var seconds = range.TotalSeconds;

        return new HttpOverview(
            count,
            count / seconds,
            count > 0 ? classes.FiveXx / (double)count : 0,
            count > 0 ? classes.FourXx / (double)count : 0,
            Agg.ReadPercentiles(doc.GetValue("p", BsonNull.Value)),
            classes);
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

        var pipeline = new[]
        {
            new BsonDocument("$match", Agg.Match(appId, range, extra.ToArray())),
            new BsonDocument("$group", Agg.HttpStatsGroup(step.Trunc()))
        };
        var buckets = (await collections.Http.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
            .ToDictionary(b => b["_id"].ToUniversalTime());

        var points = step.Buckets(range).Select(t =>
        {
            if (!buckets.TryGetValue(t, out var b)) return new HttpSeriesPoint(new DateTimeOffset(t), 0, 0, 0, null, null, null);
            var classes = Agg.ReadStatusClasses(b);
            var p = Agg.ReadPercentiles(b.GetValue("p", BsonNull.Value));
            return new HttpSeriesPoint(new DateTimeOffset(t), b.GetValue("count", 0).ToInt64(), classes.FourXx,
                classes.FiveXx, p.P50, p.P95, p.P99);
        }).ToList();

        return new HttpSeriesResponse(step.Label, points);
    }

    public async Task<IReadOnlyList<EndpointAggregate>> EndpointsAsync(string appId, TimeRange range,
        CancellationToken ct, string? env = null, string? release = null)
    {
        var groupId = new BsonDocument { { "route", "$Route" }, { "method", "$Method" } };
        var group = Agg.HttpStatsGroup(groupId);
        // $avg skips null / missing sizes, so older events without a size do not pull it down.
        group.Add("avgResponseBytes", new BsonDocument("$avg", "$ResponseSizeBytes"));
        var pipeline = new[]
        {
            new BsonDocument("$match", Agg.Match(appId, range, Agg.Dimensions(env, release))),
            new BsonDocument("$group", group),
            new BsonDocument("$sort", new BsonDocument("count", -1)),
            new BsonDocument("$limit", 500)
        };

        var results = await collections.Http.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct);
        var seconds = range.TotalSeconds;

        return results.Select(r =>
        {
            var id = r["_id"].AsBsonDocument;
            var count = r.GetValue("count", 0).ToInt64();
            var classes = Agg.ReadStatusClasses(r);
            var errors = classes.FourXx + classes.FiveXx;

            return new EndpointAggregate(
                id.GetValue("route", "").AsString,
                id.GetValue("method", "").AsString,
                count,
                classes,
                count > 0 ? errors / (double)count * 100 : 0,
                Agg.ReadPercentiles(r.GetValue("p", BsonNull.Value)),
                count / seconds,
                r.GetValue("avgResponseBytes", BsonNull.Value) is { IsNumeric: true } avg ? avg.ToDouble() : null);
        }).ToList();
    }

    private static HttpListItem Map(HttpEventReadModel d)
    {
        return new HttpListItem(d.Id.ToString(), d.Timestamp, d.Path, d.Route, d.Method, d.StatusCode, d.DurationMs, d.TraceId,
            d.Environment, d.Release);
    }
}