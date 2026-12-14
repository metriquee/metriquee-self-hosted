using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.Shared.Jobs;

/// <summary>The last run of one scheduled task (<c>scheduled_runs</c>, one document per task).</summary>
public sealed class ScheduledRunDocument
{
    [BsonId] public string Name { get; set; } = string.Empty;

    /// <summary>The day (UTC, yyyy-MM-dd) of the latest run that was started.</summary>
    public string LastRunDay { get; set; } = string.Empty;

    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public bool? Succeeded { get; set; }
    public string? Summary { get; set; }
}

/// <summary>
///     Runs a daily task once a day across all worker replicas: the first worker to claim the day runs it.
///     The documents also tell the dashboard when each background task last ran.
/// </summary>
public sealed class ScheduledRunStore(IMongoDatabase database)
{
    public const string CollectionName = "scheduled_runs";

    private IMongoCollection<ScheduledRunDocument> Collection =>
        database.GetCollection<ScheduledRunDocument>(CollectionName);

    /// <summary>Claims today's run of the task; false when it already ran (or runs) today.</summary>
    public async Task<bool> TryStartDailyAsync(string name, DateTime nowUtc, CancellationToken ct)
    {
        var day = nowUtc.ToString("yyyy-MM-dd");
        try
        {
            var result = await Collection.UpdateOneAsync(
                r => r.Name == name && r.LastRunDay != day,
                Builders<ScheduledRunDocument>.Update
                    .Set(r => r.LastRunDay, day)
                    .Set(r => r.StartedAt, nowUtc)
                    .Set(r => r.FinishedAt, null)
                    .Set(r => r.Succeeded, null)
                    .Set(r => r.Summary, null),
                new UpdateOptions { IsUpsert = true }, ct);
            return result.ModifiedCount > 0 || result.UpsertedId is not null;
        }
        catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            // Another worker's document for today already exists: the upsert lost the race.
            return false;
        }
    }

    public async Task FinishAsync(string name, bool succeeded, string summary, CancellationToken ct)
    {
        await Collection.UpdateOneAsync(r => r.Name == name, Builders<ScheduledRunDocument>.Update
            .Set(r => r.FinishedAt, DateTime.UtcNow)
            .Set(r => r.Succeeded, succeeded)
            .Set(r => r.Summary, summary), cancellationToken: ct);
    }

    public async Task<List<ScheduledRunDocument>> AllAsync(CancellationToken ct) =>
        await Collection.Find(FilterDefinition<ScheduledRunDocument>.Empty).ToListAsync(ct);
}
