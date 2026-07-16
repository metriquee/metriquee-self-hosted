using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     Mongo-backed CRUD for alert rules (<c>alert_rules</c>). Shared by the query API (operator CRUD) and
///     the worker (M5 evaluator / inline detectors load enabled rules here).
/// </summary>
public sealed class AlertRuleStore(IMongoDatabase database)
{
    public const string CollectionName = "alert_rules";

    private readonly IMongoCollection<AlertRuleDocument> _collection =
        database.GetCollection<AlertRuleDocument>(CollectionName);

    public async Task<IReadOnlyList<AlertRuleDocument>> ListAsync(CancellationToken ct) =>
        await _collection.Find(FilterDefinition<AlertRuleDocument>.Empty)
            .SortBy(r => r.Name).ToListAsync(ct);

    /// <summary>Rules targeting a specific app, including the global (<c>*</c>) rules that apply to all apps.</summary>
    public async Task<IReadOnlyList<AlertRuleDocument>> ListForAppAsync(string appId, CancellationToken ct)
    {
        var fb = Builders<AlertRuleDocument>.Filter;
        return await _collection
            .Find(fb.Or(fb.Eq(r => r.AppId, appId), fb.Eq(r => r.AppId, AlertRuleDocument.GlobalAppId)))
            .SortBy(r => r.Name).ToListAsync(ct);
    }

    public async Task<AlertRuleDocument?> GetAsync(string id, CancellationToken ct) =>
        await _collection.Find(r => r.Id == id).FirstOrDefaultAsync(ct);

    public async Task<AlertRuleDocument> CreateAsync(AlertRuleDocument doc, CancellationToken ct)
    {
        doc.Id = ObjectId.GenerateNewId().ToString();
        doc.CreatedAt = DateTime.UtcNow;
        doc.UpdatedAt = doc.CreatedAt;
        await _collection.InsertOneAsync(doc, cancellationToken: ct);
        return doc;
    }

    public async Task<bool> ReplaceAsync(AlertRuleDocument doc, CancellationToken ct)
    {
        doc.UpdatedAt = DateTime.UtcNow;
        var result = await _collection.ReplaceOneAsync(r => r.Id == doc.Id, doc, cancellationToken: ct);
        return result.MatchedCount > 0;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct)
    {
        var result = await _collection.DeleteOneAsync(r => r.Id == id, ct);
        return result.DeletedCount > 0;
    }
}
