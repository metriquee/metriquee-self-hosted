using System.Security.Cryptography;
using System.Text;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Auth;

/// <summary>Issues, looks up and consumes one-time invite and password-reset links (<c>operator_invites</c>).</summary>
public sealed class OperatorInviteStore(IMongoDatabase database)
{
    public const string CollectionName = "operator_invites";
    public static readonly TimeSpan InviteLifetime = TimeSpan.FromHours(72);
    public static readonly TimeSpan PasswordResetLifetime = TimeSpan.FromHours(1);

    private readonly IMongoCollection<OperatorInviteDocument> _collection =
        database.GetCollection<OperatorInviteDocument>(CollectionName);

    /// <summary>
    ///     Creates a link and returns its raw token (shown once). An older open link of the same kind for the
    ///     same email is cancelled, so only the newest one works.
    /// </summary>
    public async Task<(OperatorInviteDocument Invite, string Token)> CreateAsync(
        string kind, string email, string role, string createdBy, CancellationToken ct)
    {
        await _collection.DeleteManyAsync(i => i.Kind == kind && i.Email == email && i.UsedAt == null, ct);

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var now = DateTime.UtcNow;
        var doc = new OperatorInviteDocument
        {
            TokenHash = Hash(token),
            Id = Guid.NewGuid().ToString("N"),
            Kind = kind,
            Email = email,
            Role = role,
            CreatedBy = createdBy,
            CreatedAt = now,
            ExpiresAt = now + (kind == OperatorInviteKinds.PasswordReset ? PasswordResetLifetime : InviteLifetime)
        };
        await _collection.InsertOneAsync(doc, cancellationToken: ct);
        return (doc, token);
    }

    /// <summary>The open (unused, unexpired) link for a raw token, or null.</summary>
    public async Task<OperatorInviteDocument?> FindOpenAsync(string token, CancellationToken ct)
    {
        var hash = Hash(token);
        var now = DateTime.UtcNow;
        return await _collection.Find(i => i.TokenHash == hash && i.UsedAt == null && i.ExpiresAt > now)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Marks a link used. False when it was already used or has expired (so it works exactly once).</summary>
    public async Task<bool> ConsumeAsync(string token, CancellationToken ct)
    {
        var hash = Hash(token);
        var now = DateTime.UtcNow;
        var result = await _collection.UpdateOneAsync(
            i => i.TokenHash == hash && i.UsedAt == null && i.ExpiresAt > now,
            Builders<OperatorInviteDocument>.Update.Set(i => i.UsedAt, now), cancellationToken: ct);
        return result.ModifiedCount > 0;
    }

    /// <summary>The newest open invite for an email (an SSO sign-in in invited-only mode), or null.</summary>
    public async Task<OperatorInviteDocument?> FindOpenForEmailAsync(string kind, string email, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await _collection.Find(i => i.Kind == kind && i.Email == email && i.UsedAt == null && i.ExpiresAt > now)
            .SortByDescending(i => i.CreatedAt).FirstOrDefaultAsync(ct);
    }

    /// <summary>Marks a link used by its public id. False when it was already used or has expired.</summary>
    public async Task<bool> ConsumeByIdAsync(string id, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var result = await _collection.UpdateOneAsync(i => i.Id == id && i.UsedAt == null && i.ExpiresAt > now,
            Builders<OperatorInviteDocument>.Update.Set(i => i.UsedAt, now), cancellationToken: ct);
        return result.ModifiedCount > 0;
    }

    public async Task<IReadOnlyList<OperatorInviteDocument>> ListOpenAsync(string kind, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await _collection.Find(i => i.Kind == kind && i.UsedAt == null && i.ExpiresAt > now)
            .SortByDescending(i => i.CreatedAt).ToListAsync(ct);
    }

    public async Task<bool> CancelAsync(string id, CancellationToken ct)
    {
        var result = await _collection.DeleteOneAsync(i => i.Id == id && i.UsedAt == null, ct);
        return result.DeletedCount > 0;
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
