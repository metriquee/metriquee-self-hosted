using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     Append + read access to fired-alert history (<c>alert_history</c>). The worker's delivery consumer
///     appends a row per fired alert; the query API reads it for <c>GET /apps/{appId}/alerts/history</c>.
/// </summary>
public sealed class AlertHistoryStore(IMongoDatabase database)
{
    public const string CollectionName = "alert_history";

    private readonly IMongoCollection<AlertHistoryDocument> _collection =
        database.GetCollection<AlertHistoryDocument>(CollectionName);

    public async Task AddAsync(AlertHistoryDocument doc, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(doc.Id)) doc.Id = ObjectId.GenerateNewId().ToString();
        await _collection.InsertOneAsync(doc, cancellationToken: ct);
    }

    /// <summary>
    ///     Most-recent-first, app-scoped, time-bounded history, keyset-paged on <c>(FiredAt desc, Id desc)</c>.
    ///     Pass the previous page's last <c>(FiredAt, Id)</c> as the <paramref name="beforeFiredAt" /> /
    ///     <paramref name="beforeId" /> cursor to fetch the next page.
    /// </summary>
    public async Task<IReadOnlyList<AlertHistoryDocument>> ListForAppAsync(
        string appId, DateTime from, DateTime to, DateTime? beforeFiredAt, string? beforeId, int limit,
        CancellationToken ct)
    {
        var fb = Builders<AlertHistoryDocument>.Filter;
        var filters = new List<FilterDefinition<AlertHistoryDocument>>
        {
            fb.Eq(h => h.AppId, appId),
            fb.Gte(h => h.FiredAt, from),
            fb.Lte(h => h.FiredAt, to)
        };

        if (beforeFiredAt is { } bf && beforeId is { } bid)
            filters.Add(fb.Or(
                fb.Lt(h => h.FiredAt, bf),
                fb.And(fb.Eq(h => h.FiredAt, bf), fb.Lt(h => h.Id, bid))));

        var sort = Builders<AlertHistoryDocument>.Sort.Descending(h => h.FiredAt).Descending(h => h.Id);
        return await _collection.Find(fb.And(filters)).Sort(sort).Limit(limit).ToListAsync(ct);
    }
}
