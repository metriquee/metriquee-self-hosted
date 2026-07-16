using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     Mongo-backed CRUD for notification channels (<c>alert_channels</c>). Small collection read directly
///     (no cache). Shared by the query API (operator CRUD + test) and the worker (delivery, M5).
/// </summary>
public sealed class AlertChannelStore(IMongoDatabase database)
{
    public const string CollectionName = "alert_channels";

    private readonly IMongoCollection<AlertChannelDocument> _collection =
        database.GetCollection<AlertChannelDocument>(CollectionName);

    public async Task<IReadOnlyList<AlertChannelDocument>> ListAsync(CancellationToken ct) =>
        await _collection.Find(FilterDefinition<AlertChannelDocument>.Empty)
            .SortBy(c => c.Name).ToListAsync(ct);

    public async Task<IReadOnlyList<AlertChannelDocument>> GetManyAsync(
        IEnumerable<string> ids, CancellationToken ct)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0) return [];
        return await _collection.Find(Builders<AlertChannelDocument>.Filter.In(c => c.Id, idList)).ToListAsync(ct);
    }

    public async Task<AlertChannelDocument?> GetAsync(string id, CancellationToken ct) =>
        await _collection.Find(c => c.Id == id).FirstOrDefaultAsync(ct);

    public async Task<AlertChannelDocument> CreateAsync(AlertChannelDocument doc, CancellationToken ct)
    {
        doc.Id = ObjectId.GenerateNewId().ToString();
        doc.CreatedAt = DateTime.UtcNow;
        doc.UpdatedAt = doc.CreatedAt;
        await _collection.InsertOneAsync(doc, cancellationToken: ct);
        return doc;
    }

    public async Task<bool> ReplaceAsync(AlertChannelDocument doc, CancellationToken ct)
    {
        doc.UpdatedAt = DateTime.UtcNow;
        var result = await _collection.ReplaceOneAsync(c => c.Id == doc.Id, doc, cancellationToken: ct);
        return result.MatchedCount > 0;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct)
    {
        var result = await _collection.DeleteOneAsync(c => c.Id == id, ct);
        return result.DeletedCount > 0;
    }
}
