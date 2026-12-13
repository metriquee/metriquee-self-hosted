using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Storage;

/// <summary>
///     Creates the indexes the query API relies on. The worker creates none, so this makes the
///     query API self-sufficient for fast queries. Idempotent: Mongo ignores indexes that already
///     exist with the same spec. A storage hiccup is logged, not fatal (queries still run, slower).
/// </summary>
internal sealed class MongoIndexInitializer(MongoCollections collections, ILogger<MongoIndexInitializer> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var db = collections.Database;

            await CreateAsync(db, MongoCollections.HttpEvents, cancellationToken,
                Asc("ApiKey", Desc("Timestamp")),
                Asc("ApiKey", Asc("TraceId")),
                Asc("ApiKey", Asc("Path"), Asc("Method"), Desc("Timestamp")),
                Asc("ApiKey", Asc("Environment"), Desc("Timestamp")));

            // Bodies are read by _id (+ AppId); this index serves app-scoped cleanup and the retention
            // TTL that 2.1 adds alongside http_events.
            await CreateAsync(db, MongoCollections.HttpBodies, cancellationToken,
                Asc("AppId", Desc("Timestamp")));

            await CreateAsync(db, MongoCollections.ExceptionEvents, cancellationToken,
                Asc("ApiKey", Desc("Timestamp")),
                Asc("ApiKey", Asc("TraceId")),
                Asc("ApiKey", Asc("Type"), Asc("Message")),
                Asc("ApiKey", Asc("Environment"), Desc("Timestamp")));

            await CreateAsync(db, MongoCollections.ExceptionIssues, cancellationToken,
                Asc("ApiKey", Asc("Status"), Desc("LastSeen")),
                Asc("ApiKey", Asc("AssigneeEmail")));

            await CreateAsync(db, MongoCollections.MetricsEvents, cancellationToken,
                Asc("ApiKey", Desc("Timestamp")));

            await CreateAsync(db, MongoCollections.HealthEvents, cancellationToken,
                Asc("ApiKey", Desc("Timestamp")));

            logger.LogInformation("Mongo indexes ensured for query API");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to ensure Mongo indexes; queries will still run but may be slow");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    private static async Task CreateAsync(IMongoDatabase db, string collection, CancellationToken ct,
        params BsonDocument[] keys)
    {
        var models = keys.Select(k => new CreateIndexModel<BsonDocument>(k)).ToList();
        await db.GetCollection<BsonDocument>(collection).Indexes.CreateManyAsync(models, ct);
    }

    private static BsonDocument Asc(string field, params BsonDocument[] rest)
    {
        var doc = new BsonDocument(field, 1);
        foreach (var r in rest) doc.AddRange(r);
        return doc;
    }

    private static BsonDocument Desc(string field)
    {
        return new BsonDocument(field, -1);
    }
}