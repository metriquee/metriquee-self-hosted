using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     A personal API token: lets a script call the Query API as its owner with
///     <c>Authorization: Bearer mq_pat_…</c>. Only the SHA-256 hash is stored (it is the _id); the raw token is
///     shown once. <see cref="ReadOnly" /> tokens act as a viewer and may only read; the others carry the owner's
///     current role, so a role change applies to them at once.
/// </summary>
public sealed class ApiTokenDocument
{
    [BsonId] public string TokenHash { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool ReadOnly { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Null: never expires. A TTL index deletes the token once this passes.</summary>
    public DateTime? ExpiresAt { get; set; }

    public DateTime? LastUsedAt { get; set; }

    /// <summary>The last use by an AI assistant through <c>/mcp</c>; null when never used there.</summary>
    public DateTime? McpLastUsedAt { get; set; }
}

/// <summary>The token behind a request.</summary>
public sealed record ApiTokenPrincipal(string Id, string Email, string Name, bool ReadOnly);

public sealed class ApiTokenStore(IMongoDatabase database)
{
    public const string CollectionName = "operator_api_tokens";
    public const string Prefix = "mq_pat_";
    public const int MaxPerUser = 20;
    public const int MaxNameLength = 60;

    /// <summary>The lifetimes the dashboard offers; null is "never".</summary>
    public static readonly int[] AllowedDays = [30, 90, 365];

    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    private readonly IMongoCollection<ApiTokenDocument> _collection =
        database.GetCollection<ApiTokenDocument>(CollectionName);

    public static bool LooksLikeToken(string value) => value.StartsWith(Prefix, StringComparison.Ordinal);

    public async Task<long> CountForAsync(string email, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await _collection.CountDocumentsAsync(t => t.Email == email && (t.ExpiresAt == null || t.ExpiresAt > now),
            cancellationToken: ct);
    }

    /// <summary>Creates a token and returns it with the raw value, which is never readable again.</summary>
    public async Task<(ApiTokenDocument Doc, string Token)> CreateAsync(string email, string name, bool readOnly,
        int? days, CancellationToken ct)
    {
        var token = Prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var now = DateTime.UtcNow;
        var doc = new ApiTokenDocument
        {
            TokenHash = Hash(token),
            Id = Guid.NewGuid().ToString("N"),
            Email = email,
            Name = name,
            ReadOnly = readOnly,
            CreatedAt = now,
            ExpiresAt = days is { } d ? now.AddDays(d) : null
        };
        await _collection.InsertOneAsync(doc, cancellationToken: ct);
        return (doc, token);
    }

    /// <summary>
    ///     The unexpired token for a raw value, or null. Notes the last use at most once a minute;
    ///     <paramref name="mcp" />: the use is through the MCP endpoint, noted separately.
    /// </summary>
    public async Task<ApiTokenPrincipal?> ResolveAsync(string token, CancellationToken ct, bool mcp = false)
    {
        var hash = Hash(token);
        var now = DateTime.UtcNow;
        var doc = await _collection.Find(t => t.TokenHash == hash && (t.ExpiresAt == null || t.ExpiresAt > now))
            .FirstOrDefaultAsync(ct);
        if (doc is null) return null;

        var touched = mcp ? doc.McpLastUsedAt : doc.LastUsedAt;
        if (touched is null || now - touched >= TouchInterval)
        {
            var update = Builders<ApiTokenDocument>.Update.Set(t => t.LastUsedAt, now);
            if (mcp) update = update.Set(t => t.McpLastUsedAt, now);
            await _collection.UpdateOneAsync(t => t.TokenHash == hash, update, cancellationToken: ct);
        }

        return new ApiTokenPrincipal(doc.Id, doc.Email, doc.Name, doc.ReadOnly);
    }

    /// <summary>The operator's unexpired tokens, newest first.</summary>
    public async Task<IReadOnlyList<ApiTokenDocument>> ListForAsync(string email, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await _collection.Find(t => t.Email == email && (t.ExpiresAt == null || t.ExpiresAt > now))
            .SortByDescending(t => t.CreatedAt).ToListAsync(ct);
    }

    /// <summary>Unexpired tokens that an AI assistant has used, newest first; of one operator when given.</summary>
    public async Task<IReadOnlyList<ApiTokenDocument>> ListUsedWithMcpAsync(string? email, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var f = Builders<ApiTokenDocument>.Filter;
        var filter = f.Ne(t => t.McpLastUsedAt, null) & (f.Eq(t => t.ExpiresAt, null) | f.Gt(t => t.ExpiresAt, now));
        if (email is not null) filter &= f.Eq(t => t.Email, email);
        return await _collection.Find(filter).SortByDescending(t => t.CreatedAt).Limit(500).ToListAsync(ct);
    }

    /// <summary>Deletes a token that was used with MCP, whoever owns it (superadmin, MCP settings).</summary>
    public async Task<ApiTokenDocument?> RevokeUsedWithMcpAsync(string id, CancellationToken ct) =>
        await _collection.FindOneAndDeleteAsync(t => t.Id == id && t.McpLastUsedAt != null, cancellationToken: ct);

    /// <summary>Deletes one of the operator's tokens. Null when there is none; else the deleted token.</summary>
    public async Task<ApiTokenDocument?> RevokeAsync(string email, string id, CancellationToken ct) =>
        await _collection.FindOneAndDeleteAsync(t => t.Id == id && t.Email == email, cancellationToken: ct);

    /// <summary>Deletes every token of an operator (the account was deleted).</summary>
    public async Task RevokeAllForAsync(string email, CancellationToken ct) =>
        await _collection.DeleteManyAsync(t => t.Email == email, ct);

    public static async Task EnsureIndexesAsync(IMongoDatabase database, CancellationToken ct)
    {
        var keys = Builders<ApiTokenDocument>.IndexKeys;
        await database.GetCollection<ApiTokenDocument>(CollectionName).Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ApiTokenDocument>(keys.Ascending(t => t.ExpiresAt),
                new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }),
            new CreateIndexModel<ApiTokenDocument>(keys.Ascending(t => t.Email).Descending(t => t.CreatedAt)),
            new CreateIndexModel<ApiTokenDocument>(keys.Ascending(t => t.Id))
        ], ct);
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
