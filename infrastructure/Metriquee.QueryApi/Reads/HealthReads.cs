using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

public sealed class HealthReads(MongoCollections collections)
{
    /// <summary>Latest known health status for an app (used by the apps list); null if none.</summary>
    public async Task<string?> CurrentStatusAsync(string apiKey, CancellationToken ct)
    {
        return (await LatestAsync(apiKey, ct))?.Status;
    }

    /// <summary>Latest health status + timestamp for the overview tile; null if none.</summary>
    public async Task<HealthSummary?> CurrentSummaryAsync(string apiKey, CancellationToken ct)
    {
        var latest = await LatestAsync(apiKey, ct);
        return latest is null ? null : new HealthSummary(latest.Status, latest.Timestamp);
    }

    private async Task<HealthEventReadModel?> LatestAsync(string apiKey, CancellationToken ct)
    {
        return await collections.Health
            .Find(x => x.ApiKey == apiKey)
            .SortByDescending(x => x.Timestamp)
            .Limit(1)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<HealthResponse> GetAsync(string apiKey, TimeRange range, Cursor? cursor, int limit,
        CancellationToken ct, string? env = null, string? release = null)
    {
        var current = await collections.Health
            .Find(x => x.ApiKey == apiKey)
            .SortByDescending(x => x.Timestamp)
            .Limit(1)
            .FirstOrDefaultAsync(ct);

        var fb = Builders<HealthEventReadModel>.Filter;
        var filters = new List<FilterDefinition<HealthEventReadModel>>
        {
            fb.Eq(x => x.ApiKey, apiKey),
            fb.Gte(x => x.Timestamp, range.From),
            fb.Lte(x => x.Timestamp, range.To)
        };
        if (!string.IsNullOrEmpty(env)) filters.Add(fb.Eq(x => x.Environment, env));
        if (!string.IsNullOrEmpty(release)) filters.Add(fb.Eq(x => x.Release, release));
        if (cursor is { } c)
            filters.Add(fb.Or(
                fb.Lt(x => x.Timestamp, c.Timestamp),
                fb.And(fb.Eq(x => x.Timestamp, c.Timestamp), fb.Lt(x => x.Id, c.Id))));

        var sort = Builders<HealthEventReadModel>.Sort.Descending(x => x.Timestamp).Descending(x => x.Id);
        var docs = await collections.Health.Find(fb.And(filters)).Sort(sort).Limit(limit + 1).ToListAsync(ct);

        var page = Pager.Build(docs, limit,
            d => new HealthTimelinePoint(d.Timestamp, d.Category, d.Status,
                d.Entries?.ToDictionary(kv => kv.Key, kv => kv.Value.Status)),
            d => new Cursor(d.Timestamp, d.Id));

        return new HealthResponse(MapSnapshot(current), page.Items, page.NextCursor);
    }

    private static HealthSnapshot? MapSnapshot(HealthEventReadModel? doc)
    {
        if (doc is null) return null;

        var entries = (doc.Entries ?? new Dictionary<string, HealthEntryReadModel>())
            .ToDictionary(
                kv => kv.Key,
                kv => new HealthEntryView(
                    kv.Value.Status,
                    kv.Value.Description,
                    kv.Value.ExceptionMessage,
                    kv.Value.Data,
                    kv.Value.Duration.ToString(),
                    kv.Value.IntervalSeconds,
                    kv.Value.LastCheckedAt));

        return new HealthSnapshot(doc.Status, doc.Timestamp, doc.Category, entries);
    }
}