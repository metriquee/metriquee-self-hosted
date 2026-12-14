using Metriquee.Shared.Retention;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.Shared.Uptime;

/// <summary>Uptime checks, their results and outages.</summary>
public sealed class UptimeStore(IMongoDatabase database)
{
    public const string Checks = "uptime_checks";
    public const string Results = "uptime_results";
    public const string Outages = "uptime_outages";

    public IMongoCollection<UptimeCheckDocument> CheckCollection { get; } =
        database.GetCollection<UptimeCheckDocument>(Checks);

    public IMongoCollection<UptimeResultDocument> ResultCollection { get; } =
        database.GetCollection<UptimeResultDocument>(Results);

    public IMongoCollection<UptimeOutageDocument> OutageCollection { get; } =
        database.GetCollection<UptimeOutageDocument>(Outages);

    public async Task<IReadOnlyList<UptimeCheckDocument>> ListAsync(string appId, CancellationToken ct) =>
        await CheckCollection.Find(c => c.AppId == appId).SortBy(c => c.Name).ToListAsync(ct);

    public async Task<UptimeCheckDocument?> GetAsync(string appId, string id, CancellationToken ct) =>
        await CheckCollection.Find(c => c.Id == id && c.AppId == appId).FirstOrDefaultAsync(ct);

    public Task CreateAsync(UptimeCheckDocument check, CancellationToken ct) =>
        CheckCollection.InsertOneAsync(check, cancellationToken: ct);

    /// <summary>Saves the settings (not the run state) and schedules the next run now.</summary>
    public async Task<bool> UpdateSettingsAsync(UptimeCheckDocument c, CancellationToken ct)
    {
        var result = await CheckCollection.UpdateOneAsync(x => x.Id == c.Id && x.AppId == c.AppId,
            Builders<UptimeCheckDocument>.Update
                .Set(x => x.Name, c.Name).Set(x => x.Url, c.Url).Set(x => x.Method, c.Method)
                .Set(x => x.IntervalSeconds, c.IntervalSeconds).Set(x => x.TimeoutSeconds, c.TimeoutSeconds)
                .Set(x => x.ExpectedStatusMin, c.ExpectedStatusMin).Set(x => x.ExpectedStatusMax, c.ExpectedStatusMax)
                .Set(x => x.Keyword, c.Keyword).Set(x => x.MaxLatencyMs, c.MaxLatencyMs)
                .Set(x => x.Enabled, c.Enabled).Set(x => x.UpdatedAt, c.UpdatedAt).Set(x => x.UpdatedBy, c.UpdatedBy)
                .Set(x => x.NextRunAt, DateTime.UtcNow), cancellationToken: ct);
        return result.MatchedCount > 0;
    }

    /// <summary>Deletes a check with its results and outages.</summary>
    public async Task<bool> DeleteAsync(string appId, string id, CancellationToken ct)
    {
        var deleted = await CheckCollection.DeleteOneAsync(c => c.Id == id && c.AppId == appId, ct);
        if (deleted.DeletedCount == 0) return false;
        await ResultCollection.DeleteManyAsync(r => r.CheckId == id, ct);
        await OutageCollection.DeleteManyAsync(o => o.CheckId == id, ct);
        return true;
    }

    /// <summary>
    ///     Claims one due check for this worker: moves its next run a full interval ahead, so another replica does
    ///     not run it too. Null when nothing is due.
    /// </summary>
    public async Task<UptimeCheckDocument?> ClaimDueAsync(DateTime now, CancellationToken ct)
    {
        var due = await CheckCollection.Find(c => c.Enabled && c.NextRunAt <= now)
            .SortBy(c => c.NextRunAt).Limit(1).FirstOrDefaultAsync(ct);
        if (due is null) return null;
        var next = now.AddSeconds(Math.Clamp(due.IntervalSeconds, UptimeCheckDocument.MinIntervalSeconds,
            UptimeCheckDocument.MaxIntervalSeconds));
        return await CheckCollection.FindOneAndUpdateAsync<UptimeCheckDocument>(
            c => c.Id == due.Id && c.NextRunAt == due.NextRunAt,
            Builders<UptimeCheckDocument>.Update.Set(c => c.NextRunAt, next),
            new FindOneAndUpdateOptions<UptimeCheckDocument> { ReturnDocument = ReturnDocument.After }, ct);
    }

    /// <summary>
    ///     Stores a run and updates the check's state, opening or closing an outage when it changes between up and
    ///     down. Returns the previous status.
    /// </summary>
    public async Task<string> RecordAsync(UptimeCheckDocument check, UptimeResultDocument result, DateTime? certExpiresAt,
        RetentionPolicy retention, CancellationToken ct)
    {
        result.ExpireAt = retention.ExpireAt(RetentionKind.Health, result.At);
        await ResultCollection.InsertOneAsync(result, cancellationToken: ct);

        var previous = check.Status;
        var status = result.Up ? UptimeStatus.Up : UptimeStatus.Down;
        var update = Builders<UptimeCheckDocument>.Update
            .Set(c => c.Status, status)
            .Set(c => c.LastCheckedAt, result.At)
            .Set(c => c.LastStatusCode, result.StatusCode)
            .Set(c => c.LastLatencyMs, result.LatencyMs)
            .Set(c => c.LastError, result.Error);
        if (certExpiresAt is not null) update = update.Set(c => c.CertExpiresAt, certExpiresAt);
        if (previous != status) update = update.Set(c => c.StatusSince, result.At);
        await CheckCollection.UpdateOneAsync(c => c.Id == check.Id, update, cancellationToken: ct);

        if (status == UptimeStatus.Down && previous != UptimeStatus.Down)
            await OutageCollection.InsertOneAsync(new UptimeOutageDocument
            {
                Id = ObjectId.GenerateNewId(), CheckId = check.Id, AppId = check.AppId, StartedAt = result.At,
                Reason = result.Error, ExpireAt = retention.ExpireAt(RetentionKind.Health, result.At)
            }, cancellationToken: ct);
        else if (status == UptimeStatus.Up && previous == UptimeStatus.Down)
            await OutageCollection.UpdateManyAsync(o => o.CheckId == check.Id && o.EndedAt == null,
                Builders<UptimeOutageDocument>.Update.Set(o => o.EndedAt, result.At), cancellationToken: ct);

        return previous;
    }

    /// <summary>Share of passed runs per check since <paramref name="from" /> (percent), and the number of runs.</summary>
    public async Task<Dictionary<string, (double Percent, long Runs)>> UptimePercentAsync(string appId,
        DateTime from, CancellationToken ct)
    {
        var rows = await ResultCollection.Aggregate()
            .Match(r => r.AppId == appId && r.At >= from)
            .Group(new BsonDocument
            {
                { "_id", "$CheckId" },
                { "runs", new BsonDocument("$sum", 1) },
                { "up", new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray { "$Up", 1, 0 })) }
            })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r["_id"].AsString, r =>
        {
            var runs = r["runs"].ToInt64();
            return (runs == 0 ? 100 : Math.Round(r["up"].ToInt64() * 100.0 / runs, 3), runs);
        });
    }

    public static async Task EnsureIndexesAsync(IMongoDatabase database, CancellationToken ct)
    {
        await database.GetCollection<UptimeCheckDocument>(Checks).Indexes.CreateManyAsync(
        [
            new CreateIndexModel<UptimeCheckDocument>(Builders<UptimeCheckDocument>.IndexKeys
                .Ascending(c => c.Enabled).Ascending(c => c.NextRunAt)),
            new CreateIndexModel<UptimeCheckDocument>(Builders<UptimeCheckDocument>.IndexKeys.Ascending(c => c.AppId))
        ], ct);
        await database.GetCollection<UptimeResultDocument>(Results).Indexes.CreateManyAsync(
        [
            new CreateIndexModel<UptimeResultDocument>(Builders<UptimeResultDocument>.IndexKeys
                .Ascending(r => r.CheckId).Descending(r => r.At)),
            new CreateIndexModel<UptimeResultDocument>(Builders<UptimeResultDocument>.IndexKeys
                .Ascending(r => r.AppId).Descending(r => r.At))
        ], ct);
        await database.GetCollection<UptimeOutageDocument>(Outages).Indexes.CreateOneAsync(
            new CreateIndexModel<UptimeOutageDocument>(Builders<UptimeOutageDocument>.IndexKeys
                .Ascending(o => o.CheckId).Descending(o => o.StartedAt)), cancellationToken: ct);
    }
}
