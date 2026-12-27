using Metriquee.Shared.Rollups;
using Metriquee.Shared.Retention;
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
                Asc("AppId", Desc("Timestamp")),
                Asc("AppId", Asc("TraceId")),
                Asc("AppId", Asc("Route"), Asc("Method"), Desc("Timestamp")),
                Asc("AppId", Asc("Path"), Desc("Timestamp")),
                Asc("AppId", Asc("Environment"), Desc("Timestamp")));

            // Bodies are read by _id (+ AppId); this index serves app-scoped cleanup.
            await CreateAsync(db, MongoCollections.HttpBodies, cancellationToken,
                Asc("AppId", Desc("Timestamp")));

            await CreateAsync(db, MongoCollections.ExceptionEvents, cancellationToken,
                Asc("AppId", Desc("Timestamp")),
                Asc("AppId", Asc("TraceId")),
                Asc("AppId", Asc("IssueKey"), Desc("Timestamp")),
                Asc("AppId", Asc("Environment"), Desc("Timestamp")));

            await CreateAsync(db, MongoCollections.ExceptionIssues, cancellationToken,
                Asc("AppId", Asc("Status"), Desc("LastSeen")),
                Asc("AppId", Asc("AssigneeEmail")));

            await CreateAsync(db, MongoCollections.MetricsEvents, cancellationToken,
                Asc("AppId", Desc("Timestamp")));

            await CreateAsync(db, MongoCollections.HealthEvents, cancellationToken,
                Asc("AppId", Desc("Timestamp")));

            await CreateAsync(db, MongoCollections.LogEvents, cancellationToken,
                Asc("AppId", Desc("Timestamp")),
                Asc("AppId", Asc("TraceId")),
                Asc("AppId", Asc("Level"), Desc("Timestamp")),
                Asc("AppId", Asc("Category"), Desc("Timestamp")));

            // Spans are read per trace.
            await CreateAsync(db, MongoCollections.Spans, cancellationToken,
                Asc("AppId", Asc("TraceId")),
                Asc("AppId", Desc("Timestamp")));

            // Rollups are read per app and time range.
            await CreateAsync(db, HttpRollups.Minute, cancellationToken, Asc("AppId", Asc("T")));
            await CreateAsync(db, HttpRollups.Hour, cancellationToken, Asc("AppId", Asc("T")));

            await CreateAsync(db, MongoCollections.SdkDrops, cancellationToken,
                Asc("AppId", Desc("Timestamp")));

            // Retention: each telemetry document carries ExpireAt (timestamp + the app's days for its kind,
            // absent when kept without limit) and this TTL index removes it then.
            foreach (var (collection, _, _) in TelemetryCollections.All)
                await db.GetCollection<BsonDocument>(collection).Indexes.CreateOneAsync(
                    new CreateIndexModel<BsonDocument>(new BsonDocument(TelemetryCollections.ExpireAtField, 1),
                        new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }), cancellationToken: cancellationToken);

            // Expired login sessions delete themselves; sign-in checks ExpiresAt too, since the TTL
            // monitor runs only once a minute. Sessions are also listed per operator.
            await db.GetCollection<BsonDocument>(Auth.OperatorSessionStore.CollectionName).Indexes.CreateManyAsync(
            [
                new CreateIndexModel<BsonDocument>(new BsonDocument("ExpiresAt", 1),
                    new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }),
                new CreateIndexModel<BsonDocument>(new BsonDocument("Email", 1))
            ], cancellationToken);

            // Invite and password-reset links delete themselves once expired.
            await db.GetCollection<BsonDocument>(Auth.OperatorInviteStore.CollectionName).Indexes.CreateOneAsync(
                new CreateIndexModel<BsonDocument>(new BsonDocument("ExpiresAt", 1),
                    new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }), cancellationToken: cancellationToken);

            // Personal API tokens: looked up by hash (_id), listed per operator, deleted once expired.
            await Auth.ApiTokenStore.EnsureIndexesAsync(db, cancellationToken);

            // AI assistants connected over OAuth: clients, codes, connections and tokens, deleted once expired.
            await Mcp.McpOAuthStore.EnsureIndexesAsync(db, cancellationToken);

            // SSO sign-ins in progress delete themselves after 10 minutes.
            await Auth.Sso.SsoLoginStore.EnsureIndexesAsync(db, cancellationToken);

            // Uptime checks (due ones are claimed by the worker) and SLOs, per app.
            await Metriquee.Shared.Uptime.UptimeStore.EnsureIndexesAsync(db, cancellationToken);
            await Metriquee.Shared.Slo.SloStore.EnsureIndexesAsync(db, cancellationToken);

            // The audit log: newest first, by actor or action; entries delete themselves after a year.
            await Audit.AuditLog.EnsureIndexesAsync(db, cancellationToken);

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