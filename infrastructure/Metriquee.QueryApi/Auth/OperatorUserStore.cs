using MongoDB.Driver;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Mongo-backed store of operator accounts (<c>operator_users</c>). Login is not a hot path, so this
///     queries Mongo directly rather than keeping an in-memory cache.
/// </summary>
public sealed class OperatorUserStore
{
    public const string CollectionName = "operator_users";

    private readonly IMongoCollection<OperatorUserDocument> _collection;

    public OperatorUserStore(IMongoDatabase database)
    {
        _collection = database.GetCollection<OperatorUserDocument>(CollectionName);
    }

    public async Task<OperatorUserDocument?> FindAsync(string email, CancellationToken ct)
    {
        return await _collection.Find(u => u.Email == email).FirstOrDefaultAsync(ct);
    }

    public async Task<bool> ExistsAsync(string email, CancellationToken ct)
    {
        return await _collection.Find(u => u.Email == email).AnyAsync(ct);
    }

    public async Task<bool> AnyAsync(CancellationToken ct)
    {
        return await _collection.Find(FilterDefinition<OperatorUserDocument>.Empty).AnyAsync(ct);
    }

    public async Task CreateAsync(string email, string passwordHash, string role, CancellationToken ct)
    {
        await _collection.InsertOneAsync(new OperatorUserDocument
        {
            Email = email,
            PasswordHash = passwordHash,
            Role = role,
            CreatedAt = DateTime.UtcNow
        }, cancellationToken: ct);
    }
}
