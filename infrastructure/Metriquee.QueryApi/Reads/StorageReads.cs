using System.Text.Json;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Jobs;
using Metriquee.Shared.Retention;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

/// <summary>
///     How much each app stores, for Settings → Storage. Mongo document counts are exact (index counts per
///     app); sizes are estimates: count × the collection's average document size. Search counts come from a
///     terms aggregation on <c>appId</c>, sizes from the stream's average document size.
/// </summary>
public sealed class StorageReads(
    MongoCollections collections,
    RegisteredAppStore registry,
    PlatformSettingsStore settings,
    JobStore jobs,
    IHttpClientFactory httpClientFactory,
    ILogger<StorageReads> logger)
{
    public async Task<StorageResponse> ReadAsync(CancellationToken ct)
    {
        var apps = registry.Snapshot;
        var stats = new Dictionary<string, CollectionStats>();
        foreach (var (collection, _, _) in TelemetryCollections.All)
            stats[collection] = await CollectionStatsAsync(collection, ct);

        var search = await SearchStatsAsync(ct);
        var active = (await jobs.ActiveAsync(ct)).GroupBy(j => j.AppId).ToDictionary(g => g.Key, g => g.Last());

        var rows = new List<AppStorage>();
        foreach (var app in apps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
        {
            long docs = 0, bytes = 0;
            foreach (var (collection, _, _) in TelemetryCollections.All)
            {
                var count = await collections.Database.GetCollection<BsonDocument>(collection)
                    .CountDocumentsAsync(new BsonDocument("AppId", app.AppId), cancellationToken: ct);
                docs += count;
                bytes += count * stats[collection].AvgDocBytes;
            }

            var searchDocs = search?.DocsByApp.GetValueOrDefault(app.AppId) ?? 0;
            rows.Add(new AppStorage(app.AppId, app.Name, app.Env, RetentionView.From(app.Retention), docs, bytes,
                searchDocs, searchDocs * (search?.AvgDocBytes ?? 0),
                active.TryGetValue(app.AppId, out var job) ? JobView.From(job) : null));
        }

        var totals = new StorageTotals(
            stats.Values.Sum(s => s.Count),
            stats.Values.Sum(s => s.StorageBytes + s.IndexBytes),
            search?.TotalDocs ?? 0,
            search?.TotalBytes ?? 0);
        return new StorageResponse(RetentionView.From(await settings.RetentionDefaultsAsync(ct)), rows, totals,
            search is not null);
    }

    private sealed record CollectionStats(long Count, long AvgDocBytes, long StorageBytes, long IndexBytes);

    private async Task<CollectionStats> CollectionStatsAsync(string collection, CancellationToken ct)
    {
        try
        {
            var result = await collections.Database.GetCollection<BsonDocument>(collection)
                .Aggregate(PipelineDefinition<BsonDocument, BsonDocument>.Create(
                    new BsonDocument("$collStats", new BsonDocument("storageStats", new BsonDocument()))))
                .FirstOrDefaultAsync(ct);
            if (result?.GetValue("storageStats", null) is not BsonDocument s) return new CollectionStats(0, 0, 0, 0);
            return new CollectionStats(Long(s, "count"), Long(s, "avgObjSize"), Long(s, "storageSize"),
                Long(s, "totalIndexSize"));
        }
        catch (MongoCommandException)
        {
            return new CollectionStats(0, 0, 0, 0); // the collection does not exist yet
        }
    }

    private static long Long(BsonDocument d, string name) =>
        d.TryGetValue(name, out var v) && v.IsNumeric ? v.ToInt64() : 0;

    private sealed record SearchStats(long TotalDocs, long TotalBytes, long AvgDocBytes, Dictionary<string, long> DocsByApp);

    // Null when Elasticsearch cannot be reached; the page still shows the Mongo side.
    private async Task<SearchStats?> SearchStatsAsync(CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient(ElasticSearchModule.HttpClientName);
            using var statsResponse = await http.GetAsync("log-events/_stats/docs,store?ignore_unavailable=true", ct);
            if (!statsResponse.IsSuccessStatusCode) return null;
            using var statsJson = JsonDocument.Parse(await statsResponse.Content.ReadAsStringAsync(ct));
            var primaries = statsJson.RootElement.GetProperty("_all").GetProperty("primaries");
            var totalDocs = primaries.TryGetProperty("docs", out var d) ? d.GetProperty("count").GetInt64() : 0;
            var totalBytes = primaries.TryGetProperty("store", out var st) ? st.GetProperty("size_in_bytes").GetInt64() : 0;

            var byApp = new Dictionary<string, long>(StringComparer.Ordinal);
            if (totalDocs > 0)
            {
                using var content = new StringContent(
                    """{"size":0,"aggs":{"apps":{"terms":{"field":"appId","size":10000}}}}""",
                    System.Text.Encoding.UTF8, "application/json");
                using var aggResponse = await http.PostAsync("log-events/_search?ignore_unavailable=true", content, ct);
                if (aggResponse.IsSuccessStatusCode)
                {
                    using var aggJson = JsonDocument.Parse(await aggResponse.Content.ReadAsStringAsync(ct));
                    foreach (var bucket in aggJson.RootElement.GetProperty("aggregations").GetProperty("apps")
                                 .GetProperty("buckets").EnumerateArray())
                        byApp[bucket.GetProperty("key").GetString()!] = bucket.GetProperty("doc_count").GetInt64();
                }
            }

            return new SearchStats(totalDocs, totalBytes, totalDocs > 0 ? totalBytes / totalDocs : 0, byApp);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                       or KeyNotFoundException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Could not read Elasticsearch storage stats");
            return null;
        }
    }
}
