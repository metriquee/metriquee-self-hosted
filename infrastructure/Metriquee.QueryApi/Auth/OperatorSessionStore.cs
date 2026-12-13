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
    private const int MaxUserAgentLength = 200;

    private readonly IMongoCollection<OperatorSessionDocument> _collection;
    private readonly TimeSpan _ttl;

    // tokenHash -> (session, expiry UTC). Concurrent because the auth filter validates from many
    // request threads.
    private readonly ConcurrentDictionary<string, (OperatorSession Session, DateTime Expiry)> _cache =
        new(StringComparer.Ordinal);

    public OperatorSessionStore(IMongoDatabase database, IOptions<OperatorAuthSettings> settings)
    {
        _collection = database.GetCollection<OperatorSessionDocument>(CollectionName);
        _ttl = TimeSpan.FromHours(Math.Max(1, settings.Value.SessionTtlHours));
    }

    /// <summary>Creates a session and returns the raw token (shown once) plus its expiry.</summary>
    public async Task<(string Token, DateTimeOffset ExpiresAt)> CreateAsync(string email, HttpContext http,
        CancellationToken ct)
    {
        var token = "mq_op_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var hash = HashToken(token);
        var now = DateTime.UtcNow;
        var expiresAt = now.Add(_ttl);
        var userAgent = http.Request.Headers.UserAgent.ToString();

        var doc = new OperatorSessionDocument
        {
            TokenHash = hash,
            Id = Guid.NewGuid().ToString("N"),
            Email = email,
            UserAgent = userAgent.Length > MaxUserAgentLength ? userAgent[..MaxUserAgentLength] : userAgent,
            Ip = http.Connection.RemoteIpAddress?.ToString(),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = expiresAt
        };
        await _collection.InsertOneAsync(doc, cancellationToken: ct);

        _cache[hash] = (new OperatorSession(doc.Id, email), expiresAt);
        return (token, new DateTimeOffset(expiresAt, TimeSpan.Zero));
    }

    /// <summary>The session for a valid, unexpired token, or null if the token is unknown or expired.</summary>
    public async Task<OperatorSession?> ResolveAsync(string token, CancellationToken ct)
    {
        var hash = HashToken(token);

        if (_cache.TryGetValue(hash, out var cached))
        {
            if (cached.Expiry > DateTime.UtcNow) return cached.Session;
            _cache.TryRemove(hash, out _);
            return null;
        }

        var doc = await _collection.Find(s => s.TokenHash == hash).FirstOrDefaultAsync(ct);
        if (doc is null || doc.ExpiresAt <= DateTime.UtcNow) return null;

        var session = new OperatorSession(doc.Id, doc.Email);
        _cache[hash] = (session, doc.ExpiresAt);
        return session;
    }

    /// <summary>The operator's open sessions, newest first.</summary>
    public async Task<IReadOnlyList<OperatorSessionDocument>> ListForAsync(string email, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await _collection.Find(s => s.Email == email && s.ExpiresAt > now)
            .SortByDescending(s => s.LastSeenAt).ToListAsync(ct);
    }

    public async Task RevokeAsync(string token, CancellationToken ct)
    {
        var hash = HashToken(token);
        _cache.TryRemove(hash, out _);
        await _collection.DeleteOneAsync(s => s.TokenHash == hash, ct);
    }

    /// <summary>Ends one of the operator's own sessions by its public id. False when there is none.</summary>
    public async Task<bool> RevokeByIdAsync(string email, string id, CancellationToken ct)
    {
        foreach (var entry in _cache.Where(e => e.Value.Session.Id == id && e.Value.Session.Email == email).ToList())
            _cache.TryRemove(entry.Key, out _);
        var result = await _collection.DeleteOneAsync(s => s.Id == id && s.Email == email, ct);
        return result.DeletedCount > 0;
    }

    /// <summary>
    ///     Ends every session of one operator (deactivation, deletion, password change or reset), except
    ///     <paramref name="keepId" /> when given.
    /// </summary>
    public async Task RevokeAllForAsync(string email, CancellationToken ct, string? keepId = null)
    {
        foreach (var entry in _cache.Where(e => e.Value.Session.Email == email && e.Value.Session.Id != keepId).ToList())
            _cache.TryRemove(entry.Key, out _);
        await _collection.DeleteManyAsync(s => s.Email == email && s.Id != keepId, ct);
    }

    private static string HashToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }
}
