using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.Shared.Jobs;

/// <summary>Background job types the worker runs.</summary>
public static class JobTypes
{
    /// <summary>Recompute <c>ExpireAt</c> of an app's stored data after its retention changed.</summary>
    public const string RetentionApply = "retention-apply";

    /// <summary>Delete everything an app stored, then the app itself.</summary>
    public const string AppDelete = "app-delete";
}

public static class JobStatuses
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
}

/// <summary>One background job (<c>jobs</c> collection): queued by the query API, run by a worker.</summary>
public sealed class JobDocument
{
    [BsonId] public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string Status { get; set; } = JobStatuses.Queued;

    /// <summary>Steps done and in total, and what the job is doing now, for the dashboard.</summary>
    public int StepsDone { get; set; }
    public int StepsTotal { get; set; }
    public string? CurrentStep { get; set; }

    public string? Error { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }

    /// <summary>A failed attempt waits until then before the next one.</summary>
    [BsonIgnoreIfNull] public DateTime? RunAfter { get; set; }

    /// <summary>A running job whose worker stopped is taken over once this passes.</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>Finished jobs delete themselves after a week (TTL).</summary>
    [BsonIgnoreIfNull] public DateTime? ExpireAt { get; set; }
}

/// <summary>
///     Mongo-backed job queue. Any number of workers can poll it: a job is claimed atomically, and a claim is
///     a lease the running worker renews, so a job whose worker died is picked up again. Jobs are written to
///     be safe to run again from the start.
/// </summary>
public sealed class JobStore(IMongoDatabase database)
{
    public const string CollectionName = "jobs";
    public const int MaxAttempts = 5;
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan KeepFinished = TimeSpan.FromDays(7);

    private IMongoCollection<JobDocument> Collection => database.GetCollection<JobDocument>(CollectionName);

    public async Task EnsureIndexesAsync(CancellationToken ct)
    {
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<JobDocument>(Builders<JobDocument>.IndexKeys.Ascending(j => j.Status).Ascending(j => j.CreatedAt)),
            new CreateIndexModel<JobDocument>(Builders<JobDocument>.IndexKeys.Ascending(j => j.AppId).Descending(j => j.CreatedAt)),
            new CreateIndexModel<JobDocument>(Builders<JobDocument>.IndexKeys.Ascending(j => j.ExpireAt),
                new CreateIndexOptions { ExpireAfter = TimeSpan.Zero })
        ], ct);
    }

    public async Task<JobDocument> EnqueueAsync(string type, string appId, CancellationToken ct)
    {
        var job = new JobDocument
        {
            Id = ObjectId.GenerateNewId().ToString(),
            Type = type,
            AppId = appId,
            CreatedAt = DateTime.UtcNow
        };
        await Collection.InsertOneAsync(job, cancellationToken: ct);
        return job;
    }

    public async Task<JobDocument?> GetAsync(string id, CancellationToken ct) =>
        await Collection.Find(j => j.Id == id).FirstOrDefaultAsync(ct);

    /// <summary>The app's queued or running jobs, and the ones that finished in the last hour, newest first.</summary>
    public async Task<List<JobDocument>> RecentForAppAsync(string appId, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddHours(-1);
        return await Collection
            .Find(j => j.AppId == appId && (j.FinishedAt == null || j.FinishedAt > since))
            .SortByDescending(j => j.CreatedAt).Limit(20).ToListAsync(ct);
    }

    /// <summary>All queued or running jobs, for the dashboard's app list.</summary>
    public async Task<List<JobDocument>> ActiveAsync(CancellationToken ct) =>
        await Collection.Find(j => j.Status == JobStatuses.Queued || j.Status == JobStatuses.Running)
            .SortBy(j => j.CreatedAt).ToListAsync(ct);

    /// <summary>Claims the oldest queued job, or a running one whose lease ran out.</summary>
    public async Task<JobDocument?> ClaimNextAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var filter = Builders<JobDocument>.Filter.Where(j =>
            (j.Status == JobStatuses.Queued && (j.RunAfter == null || j.RunAfter <= now))
            || (j.Status == JobStatuses.Running && j.LeaseUntil < now));
        var update = Builders<JobDocument>.Update
            .Set(j => j.Status, JobStatuses.Running)
            .Set(j => j.StartedAt, now)
            .Set(j => j.LeaseUntil, now + Lease)
            .Inc(j => j.Attempts, 1);
        return await Collection.FindOneAndUpdateAsync(filter, update,
            new FindOneAndUpdateOptions<JobDocument>
            {
                Sort = Builders<JobDocument>.Sort.Ascending(j => j.CreatedAt),
                ReturnDocument = ReturnDocument.After
            }, ct);
    }

    /// <summary>Records progress and renews the lease.</summary>
    public async Task ProgressAsync(string id, int done, int total, string? step, CancellationToken ct)
    {
        await Collection.UpdateOneAsync(j => j.Id == id, Builders<JobDocument>.Update
            .Set(j => j.StepsDone, done)
            .Set(j => j.StepsTotal, total)
            .Set(j => j.CurrentStep, step)
            .Set(j => j.LeaseUntil, DateTime.UtcNow + Lease), cancellationToken: ct);
    }

    /// <summary>Extends the lease of a job that is still running.</summary>
    public async Task RenewAsync(string id, CancellationToken ct)
    {
        await Collection.UpdateOneAsync(j => j.Id == id && j.Status == JobStatuses.Running,
            Builders<JobDocument>.Update.Set(j => j.LeaseUntil, DateTime.UtcNow + Lease), cancellationToken: ct);
    }

    public async Task CompleteAsync(string id, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await Collection.UpdateOneAsync(j => j.Id == id, Builders<JobDocument>.Update
            .Set(j => j.Status, JobStatuses.Done)
            .Set(j => j.CurrentStep, null)
            .Set(j => j.FinishedAt, now)
            .Set(j => j.ExpireAt, now + KeepFinished), cancellationToken: ct);
    }

    /// <summary>Gives the job back to the queue for another try, or marks it failed after the last attempt.</summary>
    public async Task FailAsync(JobDocument job, string error, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var update = job.Attempts >= MaxAttempts
            ? Builders<JobDocument>.Update
                .Set(j => j.Status, JobStatuses.Failed)
                .Set(j => j.Error, error)
                .Set(j => j.FinishedAt, now)
                .Set(j => j.ExpireAt, now + KeepFinished)
            : Builders<JobDocument>.Update
                .Set(j => j.Status, JobStatuses.Queued)
                .Set(j => j.Error, error)
                .Set(j => j.RunAfter, now.AddSeconds(30 * job.Attempts))
                .Set(j => j.LeaseUntil, null);
        await Collection.UpdateOneAsync(j => j.Id == job.Id, update, cancellationToken: ct);
    }
}
