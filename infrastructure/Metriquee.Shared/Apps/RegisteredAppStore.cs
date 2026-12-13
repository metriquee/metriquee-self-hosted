using Microsoft.Extensions.Logging;
using Metriquee.Shared.Retention;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.Shared.Apps;

/// <summary>
///     Mongo-backed registry of apps and their ingest keys, with an in-memory snapshot. The ingest API
///     validates keys against the snapshot by hash (the hot path never touches Mongo); the query API
///     resolves apps and manages keys. The snapshot is loaded at startup and reloaded on every app-registry
///     change event (<see cref="AppRegistryChangeListener" />), with a periodic fallback reload
///     (<see cref="RegisteredAppRefreshService" />).
/// </summary>
public sealed class RegisteredAppStore
{
    private readonly IMongoCollection<RegisteredAppDocument> _collection;
    private readonly ILogger<RegisteredAppStore> _logger;

    // Reloads run one at a time, so a reload that read Mongo before a change can never finish after
    // (and overwrite) one that read it afterwards.
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    // Hash of every active (not revoked) key -> its app and key id.
    private volatile Dictionary<string, IngestKeyRef> _activeKeys = new(StringComparer.Ordinal);
    private volatile IReadOnlyList<RegisteredAppDocument> _snapshot = [];

    public RegisteredAppStore(AppRegistryOptions options, ILogger<RegisteredAppStore> logger)
    {
        _logger = logger;
        var database = new MongoClient(options.ConnectionString).GetDatabase(options.Database);
        _collection = database.GetCollection<RegisteredAppDocument>(options.Collection);
    }

    public IReadOnlyList<RegisteredAppDocument> Snapshot => _snapshot;

    /// <summary>The registry's database, for the readiness check.</summary>
    public IMongoDatabase Database => _collection.Database;

    /// <summary>Resolves a raw ingest key to its app and key id; false for an unknown or revoked key.</summary>
    public bool TryResolveKey(string rawKey, out IngestKeyRef key)
    {
        return _activeKeys.TryGetValue(IngestKeys.Hash(rawKey), out key);
    }

    public RegisteredAppDocument? ByAppId(string appId)
    {
        return _snapshot.FirstOrDefault(a => string.Equals(a.AppId, appId, StringComparison.Ordinal));
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        await _refreshGate.WaitAsync(ct);
        try
        {
            var all = await _collection.Find(FilterDefinition<RegisteredAppDocument>.Empty).ToListAsync(ct);
            var keys = new Dictionary<string, IngestKeyRef>(StringComparer.Ordinal);
            foreach (var app in all.Where(a => !a.IsDeleting))
            foreach (var key in app.Keys.Where(k => k.IsActive))
                keys[key.Hash] = new IngestKeyRef(app.AppId, key.KeyId);

            _snapshot = all;
            _activeKeys = keys;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>Registers an app with its first ingest key. The raw key is returned here and never again.</summary>
    public async Task<(RegisteredAppDocument App, string RawKey)> RegisterAsync(
        string name, string env, RetentionPolicy retention, CancellationToken ct)
    {
        var (key, rawKey) = NewKey(env);
        var doc = new RegisteredAppDocument
        {
            AppId = AppId.New(),
            Name = name,
            Env = env,
            CreatedAt = DateTime.UtcNow,
            Keys = [key],
            Retention = retention
        };

        await _collection.InsertOneAsync(doc, cancellationToken: ct);
        await RefreshAsync(ct);
        _logger.LogInformation("Registered app {AppId} ({Name}, {Env})", doc.AppId, doc.Name, doc.Env);
        return (doc, rawKey);
    }

    /// <summary>Adds a new ingest key to an app; null if the app does not exist.</summary>
    public async Task<(IngestKeyDocument Key, string RawKey)?> CreateKeyAsync(string appId, CancellationToken ct)
    {
        var app = await _collection.Find(a => a.AppId == appId && a.Status != AppStatuses.Deleting)
            .FirstOrDefaultAsync(ct);
        if (app is null) return null;

        var (key, rawKey) = NewKey(app.Env);
        var result = await _collection.UpdateOneAsync(a => a.AppId == appId && a.Status != AppStatuses.Deleting,
            Builders<RegisteredAppDocument>.Update.Push(a => a.Keys, key), cancellationToken: ct);
        if (result.MatchedCount == 0) return null;

        await RefreshAsync(ct);
        _logger.LogInformation("Created ingest key {KeyId} for app {AppId}", key.KeyId, appId);
        return (key, rawKey);
    }

    /// <summary>
    ///     Revokes one key of an app. Returns the key, or null when the app or key does not exist. Revoking
    ///     an already revoked key changes nothing.
    /// </summary>
    public async Task<IngestKeyDocument?> RevokeKeyAsync(string appId, string keyId, CancellationToken ct)
    {
        var filter = Builders<RegisteredAppDocument>.Filter.Eq(a => a.AppId, appId)
                     & Builders<RegisteredAppDocument>.Filter.ElemMatch(a => a.Keys,
                         k => k.KeyId == keyId && k.RevokedAt == null);
        var update = Builders<RegisteredAppDocument>.Update.Set("Keys.$.RevokedAt", DateTime.UtcNow);
        var result = await _collection.UpdateOneAsync(filter, update, cancellationToken: ct);

        if (result.ModifiedCount > 0)
        {
            await RefreshAsync(ct);
            _logger.LogInformation("Revoked ingest key {KeyId} of app {AppId}", keyId, appId);
        }

        var app = await _collection.Find(a => a.AppId == appId).FirstOrDefaultAsync(ct);
        return app?.Keys.FirstOrDefault(k => k.KeyId == keyId);
    }

    /// <summary>
    ///     Records when keys were last used. One bulk write for the whole set; <c>$max</c> keeps a late
    ///     write from moving a timestamp backwards.
    /// </summary>
    public async Task RecordKeyUsageAsync(IReadOnlyCollection<(IngestKeyRef Key, DateTime UsedAt)> usage,
        CancellationToken ct)
    {
        if (usage.Count == 0) return;

        var models = usage.Select(u => new UpdateOneModel<RegisteredAppDocument>(
            Builders<RegisteredAppDocument>.Filter.Eq(a => a.AppId, u.Key.AppId),
            Builders<RegisteredAppDocument>.Update.Max("Keys.$[k].LastUsedAt", u.UsedAt))
        {
            ArrayFilters =
            [
                new BsonDocumentArrayFilterDefinition<BsonDocument>(new BsonDocument("k.KeyId", u.Key.KeyId))
            ]
        }).ToList();

        await _collection.BulkWriteAsync(models, new BulkWriteOptions { IsOrdered = false }, ct);
    }

    /// <summary>Renames an app; the appId and keys do not change. Null if no app has that appId.</summary>
    public async Task<RegisteredAppDocument?> RenameAsync(string appId, string name, CancellationToken ct)
    {
        var doc = await _collection.FindOneAndUpdateAsync<RegisteredAppDocument>(
            a => a.AppId == appId && a.Status != AppStatuses.Deleting,
            Builders<RegisteredAppDocument>.Update.Set(a => a.Name, name),
            new FindOneAndUpdateOptions<RegisteredAppDocument> { ReturnDocument = ReturnDocument.After },
            ct);

        if (doc is not null)
        {
            await RefreshAsync(ct);
            _logger.LogInformation("Renamed app {AppId} to {Name}", appId, name);
        }

        return doc;
    }

    /// <summary>
    ///     Replaces the app's retention. Returns the app before and after the change, or null if no app has
    ///     that appId. Already stored data follows through a retention-apply job.
    /// </summary>
    public async Task<(RegisteredAppDocument Before, RegisteredAppDocument After)?> SetRetentionAsync(string appId,
        RetentionPolicy retention, CancellationToken ct)
    {
        var before = await _collection.FindOneAndUpdateAsync<RegisteredAppDocument>(
            a => a.AppId == appId && a.Status != AppStatuses.Deleting,
            Builders<RegisteredAppDocument>.Update.Set(a => a.Retention, retention),
            new FindOneAndUpdateOptions<RegisteredAppDocument> { ReturnDocument = ReturnDocument.Before },
            ct);
        if (before is null) return null;

        await RefreshAsync(ct);
        _logger.LogInformation("Retention of app {AppId} changed", appId);
        return (before, ByAppId(appId) ?? before);
    }

    /// <summary>
    ///     Replaces the app's log-level rules (null restores the defaults) and raises their version, which the
    ///     SDK sees on its next read. Null if no app has that appId.
    /// </summary>
    public async Task<RegisteredAppDocument?> SetLogLevelsAsync(string appId, List<LogLevelRuleDocument>? rules,
        CancellationToken ct)
    {
        var doc = await _collection.FindOneAndUpdateAsync<RegisteredAppDocument>(
            a => a.AppId == appId && a.Status != AppStatuses.Deleting,
            Builders<RegisteredAppDocument>.Update
                .Set(a => a.LogLevels, rules)
                .Inc(a => a.LogLevelsVersion, 1),
            new FindOneAndUpdateOptions<RegisteredAppDocument> { ReturnDocument = ReturnDocument.After },
            ct);

        if (doc is not null)
        {
            await RefreshAsync(ct);
            _logger.LogInformation("Log-level rules of app {AppId} set to version {Version}", appId,
                doc.LogLevelsVersion);
        }

        return doc;
    }

    /// <summary>Turns writing the app's bodies to the search index on or off; null when there is no such app.</summary>
    public async Task<RegisteredAppDocument?> SetIncludeBodiesInSearchAsync(string appId, bool include,
        CancellationToken ct)
    {
        var doc = await _collection.FindOneAndUpdateAsync<RegisteredAppDocument>(
            a => a.AppId == appId && a.Status != AppStatuses.Deleting,
            Builders<RegisteredAppDocument>.Update.Set(a => a.IncludeBodiesInSearch, include),
            new FindOneAndUpdateOptions<RegisteredAppDocument> { ReturnDocument = ReturnDocument.After },
            ct);

        if (doc is not null)
        {
            await RefreshAsync(ct);
            _logger.LogInformation("Bodies in search for app {AppId}: {Include}", appId, include);
        }

        return doc;
    }

    /// <summary>
    ///     First step of deleting an app: every key is revoked at once and the app is marked
    ///     <see cref="AppStatuses.Deleting" /> (the app-delete job then removes its data and finally the app).
    ///     Returns the app, or null if no app has that appId.
    /// </summary>
    public async Task<RegisteredAppDocument?> MarkDeletingAsync(string appId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var doc = await _collection.FindOneAndUpdateAsync<RegisteredAppDocument>(
            a => a.AppId == appId,
            Builders<RegisteredAppDocument>.Update
                .Set(a => a.Status, AppStatuses.Deleting)
                .Set("Keys.$[k].RevokedAt", now),
            new FindOneAndUpdateOptions<RegisteredAppDocument>
            {
                ReturnDocument = ReturnDocument.After,
                ArrayFilters =
                [
                    new BsonDocumentArrayFilterDefinition<BsonDocument>(
                        new BsonDocument("k.RevokedAt", BsonNull.Value))
                ]
            },
            ct);

        if (doc is not null)
        {
            await RefreshAsync(ct);
            _logger.LogInformation("App {AppId} is being deleted; all of its keys are revoked", appId);
        }

        return doc;
    }

    /// <summary>
    ///     Removes an app from the registry: the last step of the app-delete job, after its data is gone.
    ///     Returns true if an app was removed.
    /// </summary>
    public async Task<bool> DeleteAsync(string appId, CancellationToken ct)
    {
        var result = await _collection.DeleteOneAsync(a => a.AppId == appId, ct);
        if (result.DeletedCount > 0)
        {
            await RefreshAsync(ct);
            _logger.LogInformation("Deleted app {AppId}", appId);
        }

        return result.DeletedCount > 0;
    }

    private static (IngestKeyDocument Key, string RawKey) NewKey(string env)
    {
        var rawKey = IngestKeys.Generate(env);
        return (new IngestKeyDocument
        {
            KeyId = IngestKeys.NewKeyId(),
            Hash = IngestKeys.Hash(rawKey),
            Prefix = IngestKeys.Prefix(rawKey),
            CreatedAt = DateTime.UtcNow
        }, rawKey);
    }
}
