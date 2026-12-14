using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Auth.Sso;

/// <summary>One sign-in in progress: what the callback must match. Deleted on use, or by TTL after 10 minutes.</summary>
public sealed class SsoLoginDocument
{
    [BsonId] public string State { get; set; } = string.Empty;

    /// <summary>The value of the <c>mq_sso</c> cookie set on this browser, so a callback from another browser fails.</summary>
    public string Binding { get; set; } = string.Empty;

    public string Nonce { get; set; } = string.Empty;
    public string Verifier { get; set; } = string.Empty;
    public string RedirectUri { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

/// <summary>
///     Sign-ins in progress, in Mongo (<c>sso_logins</c>) rather than in memory, so the callback may reach any Query
///     API replica.
/// </summary>
public sealed class SsoLoginStore(IMongoDatabase database)
{
    public const string CollectionName = "sso_logins";
    public const string CookieName = "mq_sso";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly IMongoCollection<SsoLoginDocument> _collection =
        database.GetCollection<SsoLoginDocument>(CollectionName);

    public Task SaveAsync(SsoLoginDocument login, CancellationToken ct) =>
        _collection.InsertOneAsync(login, cancellationToken: ct);

    /// <summary>The unexpired sign-in for a state, removed so it works once.</summary>
    public async Task<SsoLoginDocument?> TakeAsync(string state, CancellationToken ct)
    {
        var doc = await _collection.FindOneAndDeleteAsync(l => l.State == state, cancellationToken: ct);
        return doc is not null && doc.ExpiresAt > DateTime.UtcNow ? doc : null;
    }

    public static async Task EnsureIndexesAsync(IMongoDatabase database, CancellationToken ct) =>
        await database.GetCollection<SsoLoginDocument>(CollectionName).Indexes.CreateOneAsync(
            new CreateIndexModel<SsoLoginDocument>(Builders<SsoLoginDocument>.IndexKeys.Ascending(l => l.ExpiresAt),
                new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }), cancellationToken: ct);
}
