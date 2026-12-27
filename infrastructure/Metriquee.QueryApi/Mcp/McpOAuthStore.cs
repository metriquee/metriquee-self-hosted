using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Mcp;

/// <summary>An assistant that registered itself (RFC 7591). Always a public client: PKCE, no secret.</summary>
public sealed class McpOAuthClientDocument
{
    [BsonId] public string ClientId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<string> RedirectUris { get; set; } = [];
    public DateTime CreatedAt { get; set; }

    /// <summary>A TTL index deletes it then: soon when nobody connects with it, else a year after the last use.</summary>
    public DateTime ExpiresAt { get; set; }
}

/// <summary>A one-time authorization code. Kept for a while after use, so a second use can be noticed.</summary>
public sealed class McpOAuthCodeDocument
{
    [BsonId] public string CodeHash { get; set; } = string.Empty;
    public string GrantId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientName { get; set; } = string.Empty;
    public string RedirectUri { get; set; } = string.Empty;
    public string Challenge { get; set; } = string.Empty;
    public string Resource { get; set; } = string.Empty;
    public bool ReadOnly { get; set; }
    public bool Used { get; set; }
    public DateTime ValidUntil { get; set; }
    public DateTime ExpiresAt { get; set; }
}

/// <summary>One person's connection of one assistant. Deleting it ends all of its tokens.</summary>
public sealed class McpOAuthGrantDocument
{
    [BsonId] public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientName { get; set; } = string.Empty;

    /// <summary>Where the assistant took the person back to; the one thing about it that is not self-declared.</summary>
    public string RedirectHost { get; set; } = string.Empty;

    /// <summary>The MCP URL the tokens are for (RFC 8707).</summary>
    public string Resource { get; set; } = string.Empty;

    public bool ReadOnly { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }

    /// <summary>Moves forward with every refresh; a TTL index deletes the connection once this passes.</summary>
    public DateTime ExpiresAt { get; set; }
}

/// <summary>An access or refresh token; only its SHA-256 hash is stored.</summary>
public sealed class McpOAuthTokenDocument
{
    [BsonId] public string TokenHash { get; set; } = string.Empty;
    public string GrantId { get; set; } = string.Empty;
    public bool Refresh { get; set; }

    /// <summary>When a refresh token was exchanged for the next one.</summary>
    public DateTime? RotatedAt { get; set; }

    public DateTime ExpiresAt { get; set; }
}

public sealed record McpTokenPair(string AccessToken, string RefreshToken, int ExpiresIn, bool ReadOnly);

/// <summary>
///     The OAuth server's state: registered clients, authorization codes, connections and their tokens. All
///     secrets are random, opaque and stored hashed, like sessions and API tokens.
/// </summary>
public sealed class McpOAuthStore(IMongoDatabase database)
{
    public const string ClientsCollection = "mcp_oauth_clients";
    public const string CodesCollection = "mcp_oauth_codes";
    public const string GrantsCollection = "mcp_oauth_grants";
    public const string TokensCollection = "mcp_oauth_tokens";
    public const string AccessPrefix = "mq_mcp_";
    private const string RefreshPrefix = "mq_mcpr_";

    public static readonly TimeSpan AccessLifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan GrantLifetime = TimeSpan.FromDays(60);
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CodeKept = TimeSpan.FromHours(1);
    private static readonly TimeSpan UnusedClientLifetime = TimeSpan.FromDays(1);
    private static readonly TimeSpan UsedClientLifetime = TimeSpan.FromDays(365);

    /// <summary>A client that lost the answer to a refresh may repeat it this long; later is a stolen token.</summary>
    private static readonly TimeSpan RotationGrace = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    private readonly IMongoCollection<McpOAuthClientDocument> _clients =
        database.GetCollection<McpOAuthClientDocument>(ClientsCollection);

    private readonly IMongoCollection<McpOAuthCodeDocument> _codes =
        database.GetCollection<McpOAuthCodeDocument>(CodesCollection);

    private readonly IMongoCollection<McpOAuthGrantDocument> _grants =
        database.GetCollection<McpOAuthGrantDocument>(GrantsCollection);

    private readonly IMongoCollection<McpOAuthTokenDocument> _tokens =
        database.GetCollection<McpOAuthTokenDocument>(TokensCollection);

    public async Task<McpOAuthClientDocument> RegisterAsync(string name, List<string> redirectUris, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var client = new McpOAuthClientDocument
        {
            ClientId = "mcp_" + RandomValue(16),
            Name = name,
            RedirectUris = redirectUris,
            CreatedAt = now,
            ExpiresAt = now + UnusedClientLifetime
        };
        await _clients.InsertOneAsync(client, cancellationToken: ct);
        return client;
    }

    public async Task<McpOAuthClientDocument?> FindClientAsync(string clientId, CancellationToken ct) =>
        await _clients.Find(c => c.ClientId == clientId).FirstOrDefaultAsync(ct);

    /// <summary>Stores an approved request and returns the raw code. The caller sets everything but the ids and times.</summary>
    public async Task<string> CreateCodeAsync(McpOAuthCodeDocument code, CancellationToken ct)
    {
        var raw = RandomValue(32);
        var now = DateTime.UtcNow;
        code.CodeHash = Hash(raw);
        code.GrantId = Guid.NewGuid().ToString("N");
        code.ValidUntil = now + CodeLifetime;
        code.ExpiresAt = now + CodeKept;
        await _codes.InsertOneAsync(code, cancellationToken: ct);
        await KeepClientAsync(code.ClientId, now, ct);
        return raw;
    }

    /// <summary>
    ///     Exchanges a code for the first tokens of a new connection. Null: unknown, expired or already used, or
    ///     not for this client, redirect URI or verifier. A second use also ends the connection the first one made.
    /// </summary>
    public async Task<(McpTokenPair Tokens, McpOAuthGrantDocument Grant)?> RedeemCodeAsync(string rawCode,
        string clientId, string? redirectUri, string verifier, string? resource, CancellationToken ct)
    {
        var hash = Hash(rawCode);
        var code = await _codes.FindOneAndUpdateAsync(c => c.CodeHash == hash && !c.Used,
            Builders<McpOAuthCodeDocument>.Update.Set(c => c.Used, true), cancellationToken: ct);
        if (code is null)
        {
            var used = await _codes.Find(c => c.CodeHash == hash).FirstOrDefaultAsync(ct);
            if (used is not null) await DeleteGrantAsync(used.GrantId, ct);
            return null;
        }

        var now = DateTime.UtcNow;
        if (code.ValidUntil <= now || code.ClientId != clientId || code.RedirectUri != redirectUri
            || (resource is not null && !SameResource(resource, code.Resource))
            || !VerifierMatches(verifier, code.Challenge))
            return null;

        var grant = new McpOAuthGrantDocument
        {
            Id = code.GrantId,
            Email = code.Email,
            ClientId = code.ClientId,
            ClientName = code.ClientName,
            RedirectHost = McpRedirectUris.Describe(code.RedirectUri),
            Resource = code.Resource,
            ReadOnly = code.ReadOnly,
            CreatedAt = now,
            ExpiresAt = now + GrantLifetime
        };
        await _grants.InsertOneAsync(grant, cancellationToken: ct);
        return (await IssueAsync(grant, now, ct), grant);
    }

    /// <summary>Exchanges a refresh token for new tokens; an old one used again ends the connection.</summary>
    public async Task<McpTokenPair?> RefreshAsync(string rawToken, string clientId, string? resource,
        CancellationToken ct)
    {
        var hash = Hash(rawToken);
        var now = DateTime.UtcNow;
        var token = await _tokens.Find(t => t.TokenHash == hash && t.Refresh && t.ExpiresAt > now)
            .FirstOrDefaultAsync(ct);
        if (token is null) return null;

        var grant = await _grants.Find(g => g.Id == token.GrantId && g.ExpiresAt > now).FirstOrDefaultAsync(ct);
        if (grant is null || grant.ClientId != clientId
            || (resource is not null && !SameResource(resource, grant.Resource))) return null;

        var rotated = await _tokens.FindOneAndUpdateAsync(t => t.TokenHash == hash && t.RotatedAt == null,
            Builders<McpOAuthTokenDocument>.Update.Set(t => t.RotatedAt, now), cancellationToken: ct);
        if (rotated is null)
        {
            var at = (await _tokens.Find(t => t.TokenHash == hash).FirstOrDefaultAsync(ct))?.RotatedAt;
            if (at is null || now - at > RotationGrace)
            {
                await DeleteGrantAsync(grant.Id, ct);
                return null;
            }
        }

        var moved = await _grants.UpdateOneAsync(g => g.Id == grant.Id,
            Builders<McpOAuthGrantDocument>.Update.Set(g => g.ExpiresAt, now + GrantLifetime), cancellationToken: ct);
        if (moved.MatchedCount == 0) return null; // Revoked in the meantime.
        await KeepClientAsync(clientId, now, ct);
        return await IssueAsync(grant, now, ct);
    }

    /// <summary>The live connection behind an access token, or null. Notes the last use at most once a minute.</summary>
    public async Task<McpOAuthGrantDocument?> ResolveAsync(string rawToken, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        var now = DateTime.UtcNow;
        var token = await _tokens.Find(t => t.TokenHash == hash && !t.Refresh && t.ExpiresAt > now)
            .FirstOrDefaultAsync(ct);
        if (token is null) return null;
        var grant = await _grants.Find(g => g.Id == token.GrantId && g.ExpiresAt > now).FirstOrDefaultAsync(ct);
        if (grant is null) return null;

        if (grant.LastUsedAt is null || now - grant.LastUsedAt >= TouchInterval)
            await _grants.UpdateOneAsync(g => g.Id == grant.Id,
                Builders<McpOAuthGrantDocument>.Update.Set(g => g.LastUsedAt, now), cancellationToken: ct);
        return grant;
    }

    /// <summary>Ends the connection an access or refresh token belongs to (RFC 7009).</summary>
    public async Task<McpOAuthGrantDocument?> RevokeByTokenAsync(string rawToken, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        var token = await _tokens.Find(t => t.TokenHash == hash).FirstOrDefaultAsync(ct);
        return token is null ? null : await DeleteGrantAsync(token.GrantId, ct);
    }

    /// <summary>Live connections, newest first; of one person when <paramref name="email" /> is set.</summary>
    public async Task<IReadOnlyList<McpOAuthGrantDocument>> ListAsync(string? email, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var filter = Builders<McpOAuthGrantDocument>.Filter.Gt(g => g.ExpiresAt, now);
        if (email is not null) filter &= Builders<McpOAuthGrantDocument>.Filter.Eq(g => g.Email, email);
        return await _grants.Find(filter).SortByDescending(g => g.CreatedAt).Limit(500).ToListAsync(ct);
    }

    /// <summary>Ends a connection; with <paramref name="email" />, only when it is that person's.</summary>
    public async Task<McpOAuthGrantDocument?> RevokeAsync(string id, string? email, CancellationToken ct)
    {
        if (email is not null && !await _grants.Find(g => g.Id == id && g.Email == email).AnyAsync(ct)) return null;
        return await DeleteGrantAsync(id, ct);
    }

    /// <summary>Ends every connection of a person (the account was deleted).</summary>
    public async Task RevokeAllForAsync(string email, CancellationToken ct)
    {
        await _codes.DeleteManyAsync(c => c.Email == email, ct);
        var ids = await _grants.Find(g => g.Email == email).Project(g => g.Id).ToListAsync(ct);
        foreach (var id in ids) await DeleteGrantAsync(id, ct);
    }

    public static async Task EnsureIndexesAsync(IMongoDatabase database, CancellationToken ct)
    {
        var ttl = new CreateIndexOptions { ExpireAfter = TimeSpan.Zero };
        await database.GetCollection<McpOAuthClientDocument>(ClientsCollection).Indexes.CreateOneAsync(
            new CreateIndexModel<McpOAuthClientDocument>(
                Builders<McpOAuthClientDocument>.IndexKeys.Ascending(c => c.ExpiresAt), ttl), cancellationToken: ct);
        await database.GetCollection<McpOAuthCodeDocument>(CodesCollection).Indexes.CreateOneAsync(
            new CreateIndexModel<McpOAuthCodeDocument>(
                Builders<McpOAuthCodeDocument>.IndexKeys.Ascending(c => c.ExpiresAt), ttl), cancellationToken: ct);
        await database.GetCollection<McpOAuthGrantDocument>(GrantsCollection).Indexes.CreateManyAsync(
        [
            new CreateIndexModel<McpOAuthGrantDocument>(
                Builders<McpOAuthGrantDocument>.IndexKeys.Ascending(g => g.ExpiresAt), ttl),
            new CreateIndexModel<McpOAuthGrantDocument>(
                Builders<McpOAuthGrantDocument>.IndexKeys.Ascending(g => g.Email).Descending(g => g.CreatedAt))
        ], ct);
        await database.GetCollection<McpOAuthTokenDocument>(TokensCollection).Indexes.CreateManyAsync(
        [
            new CreateIndexModel<McpOAuthTokenDocument>(
                Builders<McpOAuthTokenDocument>.IndexKeys.Ascending(t => t.ExpiresAt), ttl),
            new CreateIndexModel<McpOAuthTokenDocument>(
                Builders<McpOAuthTokenDocument>.IndexKeys.Ascending(t => t.GrantId))
        ], ct);
    }

    public static bool SameResource(string a, string b) =>
        string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    private async Task<McpOAuthGrantDocument?> DeleteGrantAsync(string id, CancellationToken ct)
    {
        // The connection first: without it none of its tokens resolve.
        var grant = await _grants.FindOneAndDeleteAsync(g => g.Id == id, cancellationToken: ct);
        await _tokens.DeleteManyAsync(t => t.GrantId == id, ct);
        return grant;
    }

    private async Task<McpTokenPair> IssueAsync(McpOAuthGrantDocument grant, DateTime now, CancellationToken ct)
    {
        var access = AccessPrefix + RandomValue(32);
        var refresh = RefreshPrefix + RandomValue(32);
        await _tokens.InsertManyAsync(
        [
            new McpOAuthTokenDocument { TokenHash = Hash(access), GrantId = grant.Id, ExpiresAt = now + AccessLifetime },
            new McpOAuthTokenDocument
            {
                TokenHash = Hash(refresh), GrantId = grant.Id, Refresh = true, ExpiresAt = now + GrantLifetime
            }
        ], cancellationToken: ct);
        return new McpTokenPair(access, refresh, (int)AccessLifetime.TotalSeconds, grant.ReadOnly);
    }

    // Does nothing for a client known by its metadata URL, which is not stored.
    private Task KeepClientAsync(string clientId, DateTime now, CancellationToken ct) =>
        _clients.UpdateOneAsync(c => c.ClientId == clientId,
            Builders<McpOAuthClientDocument>.Update.Set(c => c.ExpiresAt, now + UsedClientLifetime),
            cancellationToken: ct);

    private static bool VerifierMatches(string verifier, string challenge)
    {
        var computed = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(computed),
            Encoding.ASCII.GetBytes(challenge));
    }

    private static string RandomValue(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
