using System.Security.Cryptography;
using System.Text;
using Metriquee.QueryApi.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Issues and validates opaque login session tokens, kept in Mongo (<c>operator_sessions</c>) and only
///     ever stored hashed. A session ends after <see cref="OperatorAuthSettings.IdleTimeoutHours" /> without a
///     request and at most <see cref="OperatorAuthSettings.MaxLifetimeHours" /> after sign-in; a TTL index
///     deletes it afterwards. There is no in-memory cache, so a sign-out or revocation applies on every
///     replica at once.
/// </summary>
public sealed class OperatorSessionStore
{
    public const string CollectionName = "operator_sessions";
    private const int MaxUserAgentLength = 200;

    // How often a busy session writes its last-activity time (and so slides its expiry).
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    private readonly IMongoCollection<OperatorSessionDocument> _collection;
    private readonly TimeSpan _idle;
    private readonly TimeSpan _maxLifetime;

    public OperatorSessionStore(IMongoDatabase database, IOptions<OperatorAuthSettings> settings)
    {
        _collection = database.GetCollection<OperatorSessionDocument>(CollectionName);
        _idle = TimeSpan.FromHours(Math.Max(1, settings.Value.IdleTimeoutHours));
        _maxLifetime = TimeSpan.FromHours(Math.Max(settings.Value.IdleTimeoutHours, settings.Value.MaxLifetimeHours));
    }

    /// <summary>The longest a session can live, active or not.</summary>
    public TimeSpan MaxLifetime => _maxLifetime;

    /// <summary>Creates a session and returns the raw token (shown once) plus its current expiry.</summary>
    public async Task<(string Token, DateTimeOffset ExpiresAt)> CreateAsync(string email, HttpContext http,
        CancellationToken ct)
    {
        var token = "mq_op_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var now = DateTime.UtcNow;
        var userAgent = http.Request.Headers.UserAgent.ToString();

        var doc = new OperatorSessionDocument
        {
            TokenHash = HashToken(token),
            Id = Guid.NewGuid().ToString("N"),
            Email = email,
            UserAgent = userAgent.Length > MaxUserAgentLength ? userAgent[..MaxUserAgentLength] : userAgent,
            Ip = http.Connection.RemoteIpAddress?.ToString(),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = ExpiryAt(now, now)
        };
        await _collection.InsertOneAsync(doc, cancellationToken: ct);
        return (token, new DateTimeOffset(doc.ExpiresAt, TimeSpan.Zero));
    }

    /// <summary>
    ///     The session for a valid, unexpired token, or null. A request moves the idle expiry forward
    ///     (written at most once a minute per session), never past the maximum lifetime.
    /// </summary>
    public async Task<OperatorSession?> ResolveAsync(string token, CancellationToken ct)
    {
        var hash = HashToken(token);
        var now = DateTime.UtcNow;
        var doc = await _collection.Find(s => s.TokenHash == hash && s.ExpiresAt > now).FirstOrDefaultAsync(ct);
        if (doc is null) return null;

        if (now - doc.LastSeenAt >= TouchInterval)
        {
            await _collection.UpdateOneAsync(s => s.TokenHash == hash,
                Builders<OperatorSessionDocument>.Update
                    .Set(s => s.LastSeenAt, now)
                    .Set(s => s.ExpiresAt, ExpiryAt(doc.CreatedAt, now)),
                cancellationToken: ct);
        }

        return new OperatorSession(doc.Id, doc.Email);
    }

    /// <summary>The operator's open sessions, most recently active first.</summary>
    public async Task<IReadOnlyList<OperatorSessionDocument>> ListForAsync(string email, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await _collection.Find(s => s.Email == email && s.ExpiresAt > now)
            .SortByDescending(s => s.LastSeenAt).ToListAsync(ct);
    }

    public async Task RevokeAsync(string token, CancellationToken ct)
    {
        var hash = HashToken(token);
        await _collection.DeleteOneAsync(s => s.TokenHash == hash, ct);
    }

    /// <summary>Ends one of the operator's own sessions by its public id. False when there is none.</summary>
    public async Task<bool> RevokeByIdAsync(string email, string id, CancellationToken ct)
    {
        var result = await _collection.DeleteOneAsync(s => s.Id == id && s.Email == email, ct);
        return result.DeletedCount > 0;
    }

    /// <summary>
    ///     Ends every session of one operator (deactivation, deletion, password change or reset), except
    ///     <paramref name="keepId" /> when given.
    /// </summary>
    public async Task RevokeAllForAsync(string email, CancellationToken ct, string? keepId = null)
    {
        await _collection.DeleteManyAsync(s => s.Email == email && s.Id != keepId, ct);
    }

    private DateTime ExpiryAt(DateTime createdAt, DateTime lastSeenAt)
    {
        var idleEnd = lastSeenAt + _idle;
        var hardEnd = createdAt + _maxLifetime;
        return idleEnd < hardEnd ? idleEnd : hardEnd;
    }

    private static string HashToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }
}
