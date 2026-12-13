using MongoDB.Driver;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Mongo-backed store of operator accounts (<c>operator_users</c>). Account changes that could remove the
///     last active superadmin (demote, deactivate, delete) run one at a time and are refused when they would.
/// </summary>
public sealed class OperatorUserStore
{
    public const string CollectionName = "operator_users";

    // Serializes the superadmin-count check with the change it guards.
    private static readonly SemaphoreSlim GuardLock = new(1, 1);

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

    public async Task<IReadOnlyList<OperatorUserDocument>> ListAsync(CancellationToken ct)
    {
        return await _collection.Find(FilterDefinition<OperatorUserDocument>.Empty)
            .SortBy(u => u.CreatedAt).ToListAsync(ct);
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

    /// <summary>
    ///     Counts a wrong password. Reaching <paramref name="maxFailures" /> locks the account until
    ///     <paramref name="lockedUntil" /> and starts the count again. Returns the lock end when it locked.
    /// </summary>
    public async Task<DateTime?> RecordFailedLoginAsync(string email, int maxFailures, DateTime lockedUntil,
        CancellationToken ct)
    {
        var user = await _collection.FindOneAndUpdateAsync<OperatorUserDocument>(u => u.Email == email,
            Builders<OperatorUserDocument>.Update.Inc(u => u.FailedLogins, 1),
            new FindOneAndUpdateOptions<OperatorUserDocument> { ReturnDocument = ReturnDocument.After }, ct);
        if (user is null || user.FailedLogins < maxFailures) return null;

        await _collection.UpdateOneAsync(u => u.Email == email, Builders<OperatorUserDocument>.Update
            .Set(u => u.FailedLogins, 0)
            .Set(u => u.LockedUntil, lockedUntil), cancellationToken: ct);
        return lockedUntil;
    }

    public async Task ResetFailedLoginsAsync(string email, CancellationToken ct)
    {
        await _collection.UpdateOneAsync(u => u.Email == email && (u.FailedLogins != 0 || u.LockedUntil != null),
            Builders<OperatorUserDocument>.Update.Set(u => u.FailedLogins, 0).Set(u => u.LockedUntil, null),
            cancellationToken: ct);
    }

    public async Task SetPasswordAsync(string email, string passwordHash, CancellationToken ct)
    {
        await _collection.UpdateOneAsync(u => u.Email == email,
            Builders<OperatorUserDocument>.Update
                .Set(u => u.PasswordHash, passwordHash)
                .Set(u => u.FailedLogins, 0)
                .Set(u => u.LockedUntil, null), cancellationToken: ct);
    }

    /// <summary>
    ///     Changes role and/or active state. Returns the updated account, null when it does not exist, or
    ///     <see cref="LastSuperAdminException" /> when the change would leave no active superadmin.
    /// </summary>
    public async Task<OperatorUserDocument?> UpdateAsync(string email, string? role, bool? disabled, CancellationToken ct)
    {
        await GuardLock.WaitAsync(ct);
        try
        {
            var user = await FindAsync(email, ct);
            if (user is null) return null;

            var newRole = role ?? user.Role;
            var newDisabled = disabled ?? user.Disabled;
            var losesSuperAdmin = IsActiveSuperAdmin(user)
                                  && (newRole != OperatorRoles.SuperAdmin || newDisabled);
            if (losesSuperAdmin && await ActiveSuperAdminCountAsync(ct) <= 1)
                throw new LastSuperAdminException();

            var update = Builders<OperatorUserDocument>.Update
                .Set(u => u.Role, newRole)
                .Set(u => u.Disabled, newDisabled);
            return await _collection.FindOneAndUpdateAsync<OperatorUserDocument>(u => u.Email == email, update,
                new FindOneAndUpdateOptions<OperatorUserDocument> { ReturnDocument = ReturnDocument.After }, ct);
        }
        finally
        {
            GuardLock.Release();
        }
    }

    /// <summary>Deletes an account; false when it does not exist. Throws when it is the last active superadmin.</summary>
    public async Task<bool> DeleteAsync(string email, CancellationToken ct)
    {
        await GuardLock.WaitAsync(ct);
        try
        {
            var user = await FindAsync(email, ct);
            if (user is null) return false;
            if (IsActiveSuperAdmin(user) && await ActiveSuperAdminCountAsync(ct) <= 1)
                throw new LastSuperAdminException();

            var result = await _collection.DeleteOneAsync(u => u.Email == email, ct);
            return result.DeletedCount > 0;
        }
        finally
        {
            GuardLock.Release();
        }
    }

    private static bool IsActiveSuperAdmin(OperatorUserDocument u) => u.Role == OperatorRoles.SuperAdmin && !u.Disabled;

    private Task<long> ActiveSuperAdminCountAsync(CancellationToken ct) =>
        _collection.CountDocumentsAsync(u => u.Role == OperatorRoles.SuperAdmin && !u.Disabled, cancellationToken: ct);
}

/// <summary>The change would leave the instance without an active superadmin.</summary>
public sealed class LastSuperAdminException()
    : InvalidOperationException("The last active superadmin cannot be removed, deactivated or demoted.");
