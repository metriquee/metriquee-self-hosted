using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Jobs;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

public sealed class AppReads(MongoCollections collections, HealthReads health, AppRegistry registry, JobStore jobs)
{
    private static readonly string[] AllCollections =
    [
        MongoCollections.HttpEvents,
        MongoCollections.ExceptionEvents,
        MongoCollections.MetricsEvents,
        MongoCollections.HealthEvents
    ];

    /// <summary>Every registered app with its last activity and current health. Only the registry counts.</summary>
    public async Task<IReadOnlyList<AppSummary>> AllAsync(CancellationToken ct)
    {
        var summaries = new List<AppSummary>();
        var deleting = registry.All.Any(a => a.Status == AppStatuses.Deleting)
            ? (await jobs.ActiveAsync(ct)).Where(j => j.Type == JobTypes.AppDelete).ToDictionary(j => j.AppId)
            : [];
        foreach (var app in registry.All)
        {
            if (app.Status == AppStatuses.Deleting)
            {
                // Its data is going away: no activity lookups, just the deletion's progress.
                summaries.Add(new AppSummary(app.AppId, app.Name, app.Env, app.CreatedAt, null, null, app.Status,
                    deleting.TryGetValue(app.AppId, out var job) ? JobView.From(job) : null));
                continue;
            }

            summaries.Add(new AppSummary(
                app.AppId, app.Name, app.Env, app.CreatedAt,
                await LastSeenAsync(app.AppId, ct),
                await health.CurrentStatusAsync(app.AppId, ct),
                app.Status, null));
        }

        return summaries.OrderByDescending(s => s.LastSeenAt ?? DateTimeOffset.MinValue).ToList();
    }

    /// <summary>Distinct Environment / Release values an app has reported (for filter dropdowns).</summary>
    public async Task<DimensionsResponse> DimensionsAsync(string appId, CancellationToken ct)
    {
        var scope = Builders<HttpEventReadModel>.Filter.Eq(x => x.AppId, appId);

        var envs = await collections.Http.Distinct(x => x.Environment, scope, cancellationToken: ct).ToListAsync(ct);
        var releases = await collections.Http.Distinct(x => x.Release, scope, cancellationToken: ct).ToListAsync(ct);

        return new DimensionsResponse(Clean(envs), Clean(releases));
    }

    /// <summary>Events the app's SDK reported as dropped in the range; null when none were.</summary>
    public async Task<DroppedEvents?> DroppedAsync(string appId, TimeRange range, CancellationToken ct,
        string? env = null, string? release = null)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", Agg.Match(appId, range, Agg.Dimensions(env, release))),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", BsonNull.Value },
                { "count", new BsonDocument("$sum", "$Dropped") },
                { "lastAt", new BsonDocument("$max", "$Timestamp") }
            })
        };

        var doc = await collections.Database.GetCollection<BsonDocument>(MongoCollections.SdkDrops)
            .Aggregate<BsonDocument>(pipeline, cancellationToken: ct).FirstOrDefaultAsync(ct);
        if (doc is null) return null;

        var count = doc.GetValue("count", 0).ToInt64();
        return count > 0
            ? new DroppedEvents(count, new DateTimeOffset(doc["lastAt"].ToUniversalTime(), TimeSpan.Zero))
            : null;
    }

    private static IReadOnlyList<string> Clean(IEnumerable<string?> values)
    {
        return values.Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).OrderBy(v => v).ToList();
    }

    private async Task<DateTimeOffset?> LastSeenAsync(string appId, CancellationToken ct)
    {
        DateTimeOffset? max = null;
        foreach (var name in AllCollections)
        {
            var ts = await LatestTimestampAsync(name, appId, ct);
            if (ts is { } v && (max is null || v > max)) max = v;
        }

        return max;
    }

    private async Task<DateTimeOffset?> LatestTimestampAsync(string collection, string appId, CancellationToken ct)
    {
        var doc = await collections.Database.GetCollection<BsonDocument>(collection)
            .Find(new BsonDocument("AppId", appId))
            .Sort(new BsonDocument("Timestamp", -1))
            .Project(new BsonDocument { { "Timestamp", 1 }, { "_id", 0 } })
            .Limit(1)
            .FirstOrDefaultAsync(ct);

        if (doc is null || !doc.TryGetValue("Timestamp", out var ts) || ts.IsBsonNull) return null;
        return new DateTimeOffset(ts.ToUniversalTime(), TimeSpan.Zero);
    }
}
