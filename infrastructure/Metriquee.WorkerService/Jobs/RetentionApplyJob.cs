using Metriquee.Shared.Apps;
using Metriquee.Shared.Jobs;
using Metriquee.Shared.Retention;
using Metriquee.WorkerService.Search;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Jobs;

/// <summary>
///     After an app's retention changed: recomputes <c>ExpireAt</c> of everything the app already stored
///     (timestamp + the new days, or no expiry when unlimited), so a shorter retention removes old data and a
///     longer one keeps it; then deletes search documents older than the new retention. Reads the app's
///     current retention, so running it again (or after a later change) gives the same result.
/// </summary>
public sealed class RetentionApplyJob(
    IMongoDatabase database,
    RegisteredAppStore registry,
    SearchMaintenance search,
    ILogger<RetentionApplyJob> logger) : IJobHandler
{
    public string Type => JobTypes.RetentionApply;

    public async Task RunAsync(JobDocument job, JobProgress progress, CancellationToken ct)
    {
        await registry.RefreshAsync(ct);
        var app = registry.ByAppId(job.AppId);
        if (app is null) return; // deleted meanwhile: nothing left to apply to

        var retention = app.Retention;
        var steps = TelemetryCollections.All.Count + 1;
        var done = 0;
        foreach (var telemetry in TelemetryCollections.All)
        {
            var collection = telemetry.Collection;
            await progress.StepAsync(done, steps, collection, ct);
            var update = new PipelineUpdateDefinition<BsonDocument>(new[] { ExpireAtStage(telemetry.DaysFor(retention), telemetry.TimeField) });
            var result = await database.GetCollection<BsonDocument>(collection)
                .UpdateManyAsync(new BsonDocument("AppId", app.AppId), update, cancellationToken: ct);
            logger.LogInformation("Retention of app {AppId}: {Count} {Collection} document(s) updated", app.AppId,
                result.ModifiedCount, collection);
            done++;
        }

        await progress.StepAsync(done, steps, "search", ct);
        var deleted = await search.DeleteExpiredAsync(app.AppId, retention, ct);
        logger.LogInformation("Retention of app {AppId}: {Count} expired search document(s) deleted", app.AppId,
            deleted);
        await progress.StepAsync(steps, steps, null, ct);
    }

    internal static BsonDocument ExpireAtStage(int? days, string timeField) =>
        days is { } d
            ? new BsonDocument("$set", new BsonDocument(TelemetryCollections.ExpireAtField,
                new BsonDocument("$dateAdd", new BsonDocument
                {
                    { "startDate", "$" + timeField }, { "unit", "day" }, { "amount", d }
                })))
            : new BsonDocument("$unset", TelemetryCollections.ExpireAtField);
}
