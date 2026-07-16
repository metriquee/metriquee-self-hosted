using MongoDB.Driver;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     The cooldown / firing-state ledger for alert rules (<c>alert_state</c>). Owned by the publishing side
///     so the delivery consumer stays a dumb fan-out:
///     <list type="bullet">
///         <item><see cref="TryBeginFiringAsync" /> atomically claims a fire slot — true means "publish",
///         false means "still in cooldown, suppress". Re-firing is allowed once the cooldown elapses, which
///         doubles as a "still firing" reminder for threshold rules.</item>
///         <item><see cref="TryRecoverAsync" /> flips a firing key back to healthy exactly once, so a
///         back-to-normal notification is sent on the transition and never repeated.</item>
///     </list>
/// </summary>
public sealed class AlertStateStore(IMongoDatabase database)
{
    public const string CollectionName = "alert_state";

    private readonly IMongoCollection<AlertStateDocument> _collection =
        database.GetCollection<AlertStateDocument>(CollectionName);

    /// <summary>
    ///     Atomically claims the right to fire for <paramref name="key" />. Returns true if the caller should
    ///     publish (no prior state, or the cooldown has elapsed); false if a fire is already in flight within
    ///     the cooldown window. The conditional upsert relies on a duplicate-key collision to mean "exists but
    ///     in cooldown".
    /// </summary>
    public async Task<bool> TryBeginFiringAsync(
        string key, string ruleId, TimeSpan cooldown, DateTime now, CancellationToken ct)
    {
        var cutoff = now - cooldown;
        var fb = Builders<AlertStateDocument>.Filter;
        var filter = fb.And(
            fb.Eq(s => s.Id, key),
            fb.Or(fb.Eq(s => s.Firing, false), fb.Lte(s => s.LastFiredAt, cutoff)));

        var update = Builders<AlertStateDocument>.Update
            .Set(s => s.RuleId, ruleId)
            .Set(s => s.Firing, true)
            .Set(s => s.LastFiredAt, now)
            .Set(s => s.UpdatedAt, now);

        try
        {
            // The filter equality on _id seeds the inserted document on upsert; the $or only ever narrows an
            // *existing* row, so a no-match means either "fresh key" (insert) or "in cooldown" (dup-key below).
            await _collection.FindOneAndUpdateAsync(filter, update,
                new FindOneAndUpdateOptions<AlertStateDocument> { IsUpsert = true }, ct);
            return true;
        }
        catch (MongoException ex) when (IsDuplicateKey(ex))
        {
            return false;
        }
    }

    /// <summary>
    ///     Flips <paramref name="key" /> from firing to healthy. Returns true only if it was actually firing
    ///     (so the caller publishes a single recovery notification); false if it was already healthy/absent.
    /// </summary>
    public async Task<bool> TryRecoverAsync(string key, DateTime now, CancellationToken ct)
    {
        var fb = Builders<AlertStateDocument>.Filter;
        var filter = fb.And(fb.Eq(s => s.Id, key), fb.Eq(s => s.Firing, true));

        var update = Builders<AlertStateDocument>.Update
            .Set(s => s.Firing, false)
            .Set(s => s.LastRecoveredAt, now)
            .Set(s => s.UpdatedAt, now);

        var previous = await _collection.FindOneAndUpdateAsync(filter, update,
            new FindOneAndUpdateOptions<AlertStateDocument> { IsUpsert = false }, ct);
        return previous is not null;
    }

    private static bool IsDuplicateKey(MongoException ex) => ex switch
    {
        MongoCommandException ce => ce.Code == 11000,
        MongoWriteException we => we.WriteError?.Category == ServerErrorCategory.DuplicateKey,
        MongoBulkWriteException be => be.WriteErrors.Any(e => e.Category == ServerErrorCategory.DuplicateKey),
        _ => false
    };
}
