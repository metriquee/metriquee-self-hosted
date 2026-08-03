using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

public sealed class AppReads(
    MongoCollections collections, HealthReads health, AppRegistry registry, IngestBaseUrlResolver ingest)
{
    // Resolved per call: when Ingest__BaseUrl is unset this follows the host the
    // operator actually reached the dashboard on.
    private string IngestBaseUrl => ingest.Resolve();


    private static readonly string[] AllCollections =
    [
        MongoCollections.HttpEvents,
        MongoCollections.ExceptionEvents,
        MongoCollections.MetricsEvents,
        MongoCollections.HealthEvents
    ];

    public async Task<IReadOnlyList<AppSummary>> AllAsync(CancellationToken ct)
    {
        var summaries = new List<AppSummary>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var app in registry.All)
        {
            summaries.Add(new AppSummary(
                app.AppId, app.Name, true,
                await LastSeenAsync(app.ApiKey, ct),
                await health.CurrentStatusAsync(app.ApiKey, ct),
                ConnectionStrings.Build(IngestBaseUrl, app.ApiKey)));
            seen.Add(app.AppId);
        }

        // Best-effort discovery of apps that reported but aren't registered: shown but not drillable.
        try
        {
            var keys = await collections.Http
                .Distinct(x => x.ApiKey, FilterDefinition<HttpEventReadModel>.Empty, cancellationToken: ct)
                .ToListAsync(ct);

            foreach (var key in keys)
            {
                var appId = AppRegistry.ComputeAppId(key);
                if (!seen.Add(appId)) continue;

                summaries.Add(new AppSummary(
                    appId, appId, false,
                    await LastSeenAsync(key, ct),
                    await health.CurrentStatusAsync(key, ct),
                    ConnectionStrings.Build(IngestBaseUrl, key)));
            }
        }
        catch
        {
            // ignore — registered apps are still returned
        }

        return summaries.OrderByDescending(s => s.LastSeenAt ?? DateTimeOffset.MinValue).ToList();
    }

    /// <summary>Distinct Environment / Release values an app has reported (for filter dropdowns).</summary>
    public async Task<DimensionsResponse> DimensionsAsync(string apiKey, CancellationToken ct)
    {
        var scope = Builders<HttpEventReadModel>.Filter.Eq(x => x.ApiKey, apiKey);

        var envs = await collections.Http.Distinct(x => x.Environment, scope, cancellationToken: ct).ToListAsync(ct);
        var releases = await collections.Http.Distinct(x => x.Release, scope, cancellationToken: ct).ToListAsync(ct);

        return new DimensionsResponse(Clean(envs), Clean(releases));
    }

    private static IReadOnlyList<string> Clean(IEnumerable<string?> values)
    {
        return values.Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).OrderBy(v => v).ToList();
    }

    private async Task<DateTimeOffset?> LastSeenAsync(string apiKey, CancellationToken ct)
    {
        DateTimeOffset? max = null;
        foreach (var name in AllCollections)
        {
            var ts = await LatestTimestampAsync(name, apiKey, ct);
            if (ts is { } v && (max is null || v > max)) max = v;
        }

        return max;
    }

    private async Task<DateTimeOffset?> LatestTimestampAsync(string collection, string apiKey, CancellationToken ct)
    {
        var doc = await collections.Database.GetCollection<BsonDocument>(collection)
            .Find(new BsonDocument("ApiKey", apiKey))
            .Sort(new BsonDocument("Timestamp", -1))
            .Project(new BsonDocument { { "Timestamp", 1 }, { "_id", 0 } })
            .Limit(1)
            .FirstOrDefaultAsync(ct);

        if (doc is null || !doc.TryGetValue("Timestamp", out var ts) || ts.IsBsonNull) return null;
        return new DateTimeOffset(ts.ToUniversalTime(), TimeSpan.Zero);
    }
}