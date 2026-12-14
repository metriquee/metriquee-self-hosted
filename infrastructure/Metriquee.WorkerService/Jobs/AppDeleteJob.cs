using Metriquee.Shared.Slo;
using Metriquee.Shared.Uptime;
using Metriquee.Shared.Alerting;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Jobs;
using Metriquee.Shared.Retention;
using Metriquee.WorkerService.Search;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Jobs;

/// <summary>
///     Deletes everything an app stored, then the app: every telemetry collection, its search documents, its
///     own alert rules with their state, and its alert history. The keys were revoked when the deletion was
///     asked for, and batches still queued for the app are dropped by the consumer. Each step deletes by
///     <c>AppId</c>, so running the job again after a failure just finishes the work.
/// </summary>
public sealed class AppDeleteJob(
    IMongoDatabase database,
    RegisteredAppStore registry,
    SearchMaintenance search,
    ILogger<AppDeleteJob> logger) : IJobHandler
{
    public string Type => JobTypes.AppDelete;

    public async Task RunAsync(JobDocument job, JobProgress progress, CancellationToken ct)
    {
        var appId = job.AppId;
        var byApp = new BsonDocument("AppId", appId);
        var steps = TelemetryCollections.All.Count + 5;
        var done = 0;

        foreach (var (collection, _, _) in TelemetryCollections.All)
        {
            await progress.StepAsync(done++, steps, collection, ct);
            var result = await database.GetCollection<BsonDocument>(collection).DeleteManyAsync(byApp, ct);
            logger.LogInformation("Deleting app {AppId}: {Count} {Collection} document(s) removed", appId,
                result.DeletedCount, collection);
        }

        await progress.StepAsync(done++, steps, "search", ct);
        var searchDeleted = await search.DeleteAppAsync(appId, ct);
        logger.LogInformation("Deleting app {AppId}: {Count} search document(s) removed", appId, searchDeleted);

        // The app's own rules and their runtime state; rules for all apps stay. A global rule's state for this
        // app is keyed "{ruleId}:{appId}...", so state ids naming the app go too.
        await progress.StepAsync(done++, steps, "alert rules", ct);
        var rules = database.GetCollection<BsonDocument>(AlertRuleStore.CollectionName);
        var ruleIds = await rules.Find(byApp).Project(new BsonDocument("_id", 1)).ToListAsync(ct);
        var states = database.GetCollection<BsonDocument>(AlertStateStore.CollectionName);
        await states.DeleteManyAsync(new BsonDocument("$or", new BsonArray
        {
            new BsonDocument("RuleId", new BsonDocument("$in", new BsonArray(ruleIds.Select(r => r["_id"].ToString())))),
            new BsonDocument("_id", new BsonDocument("$regex", new BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(appId))))
        }), ct);
        await rules.DeleteManyAsync(byApp, ct);

        await progress.StepAsync(done++, steps, "alert history", ct);
        await database.GetCollection<BsonDocument>(AlertHistoryStore.CollectionName).DeleteManyAsync(byApp, ct);

        // Its uptime checks (their runs and outages went with the telemetry) and SLOs.
        await progress.StepAsync(done++, steps, "uptime checks and SLOs", ct);
        await database.GetCollection<BsonDocument>(UptimeStore.Checks).DeleteManyAsync(byApp, ct);
        await database.GetCollection<BsonDocument>(SloStore.CollectionName).DeleteManyAsync(byApp, ct);

        await progress.StepAsync(done, steps, "app", ct);
        await registry.DeleteAsync(appId, ct);
        logger.LogInformation("App {AppId} deleted", appId);
    }
}
