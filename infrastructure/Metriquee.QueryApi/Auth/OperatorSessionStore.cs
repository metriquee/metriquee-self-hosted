using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Metriquee.QueryApi.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Issues and validates opaque login session tokens. Valid token hashes are cached in memory for
///     fast per-request validation (the auth filter runs on every API call); on a cache miss — e.g. the
///     first request after a restart — it falls back to Mongo (<c>operator_sessions</c>) so sessions
///     survive restarts. Tokens are only ever stored hashed.
/// </summary>
public sealed class OperatorSessionStore
{
    public const string CollectionName = "operator_sessions";

    private readonly IMongoCollection<OperatorSessionDocument> _collection;
    private readonly TimeSpan _ttl;

    // tokenHash -> (operator email, expiry UTC). Concurrent because the auth filter validates from many
    // request threads. Caching the email too lets the filter surface the operator without a Mongo hit.
    private readonly ConcurrentDictionary<string, (string Email, DateTime Expiry)> _cache =
        new(StringComparer.Ordinal);

    public OperatorSessionStore(IMongoDatabase database, IOptions<OperatorAuthSettings> settings)
    {
        _collection = database.GetCollection<OperatorSessionDocument>(CollectionName);
        _ttl = TimeSpan.FromHours(Math.Max(1, settings.Value.SessionTtlHours));
    }

    /// <summary>Creates a session and returns the raw token (shown once) plus its expiry.</summary>
    public async Task<(string Token, DateTimeOffset ExpiresAt)> CreateAsync(string email, CancellationToken ct)
    {
        var token = "mq_op_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var hash = HashToken(token);
        var expiresAt = DateTimeOffset.UtcNow.Add(_ttl);

        await _collection.InsertOneAsync(new OperatorSessionDocument
        {
            TokenHash = hash,
            Email = email,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = expiresAt.UtcDateTime
        }, cancellationToken: ct);

        _cache[hash] = (email, expiresAt.UtcDateTime);
        return (token, expiresAt);
    }

    /// <summary>
    ///     Returns the operator email for a valid, unexpired session token, or null if the token is
    ///     unknown or expired. Used by the auth filter to both authorize and identify the caller.
    /// </summary>
    public async Task<string?> ResolveAsync(string token, CancellationToken ct)
    {
        var hash = HashToken(token);

        if (_cache.TryGetValue(hash, out var cached))
        {
            if (cached.Expiry > DateTime.UtcNow) return cached.Email;
            _cache.TryRemove(hash, out _);
            return null;
        }

        var doc = await _collection.Find(s => s.TokenHash == hash).FirstOrDefaultAsync(ct);
        if (doc is null || doc.ExpiresAt <= DateTime.UtcNow) return null;

        _cache[hash] = (doc.Email, doc.ExpiresAt);
        return doc.Email;
    }

    public async Task<bool> IsValidAsync(string token, CancellationToken ct)
    {
        return await ResolveAsync(token, ct) is not null;
    }

    public async Task RevokeAsync(string token, CancellationToken ct)
    {
        var hash = HashToken(token);
        _cache.TryRemove(hash, out _);
        await _collection.DeleteOneAsync(s => s.TokenHash == hash, ct);
    }

    /// <summary>Ends every session of one operator (deactivation, deletion, password change or reset).</summary>
    public async Task RevokeAllForAsync(string email, CancellationToken ct)
    {
        foreach (var entry in _cache.Where(e => e.Value.Email == email).ToList())
            _cache.TryRemove(entry.Key, out _);
        await _collection.DeleteManyAsync(s => s.Email == email, ct);
    }

    private static string HashToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }
}
