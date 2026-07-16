using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.Shared.Alerting;

/// <summary>
///     Ensures the indexes the alerting collections rely on. Idempotent (Mongo ignores identical specs)
///     and best-effort — a storage hiccup is logged, not fatal.
/// </summary>
public sealed class AlertIndexInitializer(IMongoDatabase database, ILogger<AlertIndexInitializer> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Rules are loaded per-app (incl. global "*") and filtered by Enabled by the M5 evaluator.
            await database.GetCollection<BsonDocument>(AlertRuleStore.CollectionName).Indexes.CreateManyAsync(
            [
                new CreateIndexModel<BsonDocument>(new BsonDocument { { "AppId", 1 }, { "Enabled", 1 } })
            ], cancellationToken);

            // History is read most-recent-first, scoped to one app.
            await database.GetCollection<BsonDocument>(AlertHistoryStore.CollectionName).Indexes.CreateManyAsync(
            [
                new CreateIndexModel<BsonDocument>(new BsonDocument { { "AppId", 1 }, { "FiredAt", -1 } })
            ], cancellationToken);

            logger.LogInformation("Alerting Mongo indexes ensured");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to ensure alerting Mongo indexes; CRUD still works, queries may be slower");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
