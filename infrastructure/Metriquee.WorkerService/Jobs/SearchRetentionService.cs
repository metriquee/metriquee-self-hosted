using Metriquee.Shared.Apps;
using Metriquee.Shared.Jobs;
using Metriquee.WorkerService.Search;

namespace Metriquee.WorkerService.Jobs;

/// <summary>
///     Nightly retention for search. Mongo removes expired documents itself (TTL), but the shared
///     Elasticsearch data stream only rolls over daily (its ILM policy deletes nothing, since apps keep data
///     for different times), so once a day this deletes each app's search documents older than its
///     retention. Kinds kept without limit are skipped. One worker replica runs it per day.
/// </summary>
public sealed class SearchRetentionService(
    RegisteredAppStore registry,
    ScheduledRunStore runs,
    SearchMaintenance search,
    TimeProvider time,
    ILogger<SearchRetentionService> logger) : BackgroundService
{
    public const string TaskName = "search-retention";

    /// <summary>The run starts at or after this hour (UTC), when traffic is usually lowest.</summary>
    public const int RunHourUtc = 3;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = time.GetUtcNow().UtcDateTime;
                if (now.Hour >= RunHourUtc && await runs.TryStartDailyAsync(TaskName, now, stoppingToken))
                    await RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Search retention check failed; trying again later");
            }

            await Task.Delay(CheckInterval, time, stoppingToken);
        }
    }

    internal async Task RunAsync(CancellationToken ct)
    {
        await registry.RefreshAsync(ct);
        long deleted = 0;
        var failed = new List<string>();
        foreach (var app in registry.Snapshot)
        {
            try
            {
                deleted += await search.DeleteExpiredAsync(app.AppId, app.Retention, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add(app.AppId);
                logger.LogWarning(ex, "Search retention failed for app {AppId}", app.AppId);
            }
        }

        // Days whose every document expired leave empty backing indices behind; drop them.
        var dropped = 0;
        try
        {
            dropped = (await search.DeleteEmptyBackingIndicesAsync(ct)).Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failed.Add("empty-index cleanup");
            logger.LogWarning(ex, "Could not delete empty search backing indices");
        }

        var summary = $"{deleted} expired search document(s) deleted across {registry.Snapshot.Count} app(s), " +
                      $"{dropped} empty backing index(es) removed" +
                      (failed.Count > 0 ? $"; failed for {failed.Count}: {string.Join(", ", failed)}" : "");
        logger.LogInformation("Search retention: {Summary}", summary);
        await runs.FinishAsync(TaskName, failed.Count == 0, summary, ct);
    }
}
