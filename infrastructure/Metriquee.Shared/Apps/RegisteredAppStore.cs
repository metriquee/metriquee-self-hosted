using Microsoft.Extensions.Logging;
using MongoDB.Driver;

namespace Metriquee.Shared.Apps;

/// <summary>
///     Mongo-backed registry of runtime-registered apps with an in-memory cached snapshot. The ingest API
///     validates ingest keys against the cache (hot path stays in-memory); the query API resolves appIds
///     and registers new apps. The cache is loaded at startup and reloaded on every app-registry change event
///     (<see cref="AppRegistryChangeListener" />), with a periodic fallback reload
///     (<see cref="RegisteredAppRefreshService" />).
/// </summary>
public sealed class RegisteredAppStore
{
    private readonly IMongoCollection<RegisteredAppDocument> _collection;
    private readonly ILogger<RegisteredAppStore> _logger;

    // Reloads run one at a time, so a reload that read Mongo before a change can never finish after
    // (and overwrite) one that read it afterwards.
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private volatile HashSet<string> _keys = new(StringComparer.Ordinal);
    private volatile IReadOnlyList<RegisteredAppDocument> _snapshot = [];

    public RegisteredAppStore(AppRegistryOptions options, ILogger<RegisteredAppStore> logger)
    {
        _logger = logger;
        var database = new MongoClient(options.ConnectionString).GetDatabase(options.Database);
        _collection = database.GetCollection<RegisteredAppDocument>(options.Collection);
    }

    public IReadOnlyList<RegisteredAppDocument> Snapshot => _snapshot;

    public bool IsValidKey(string apiKey)
    {
        return _keys.Contains(apiKey);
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
            _snapshot = all;
            _keys = all.Select(a => a.ApiKey).ToHashSet(StringComparer.Ordinal);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public async Task<RegisteredAppDocument> RegisterAsync(string name, string env, CancellationToken ct)
    {
        var apiKey = AppId.GenerateApiKey(env);
        var doc = new RegisteredAppDocument
        {
            AppId = AppId.Compute(apiKey),
            Name = name,
            ApiKey = apiKey,
            Env = env,
            CreatedAt = DateTime.UtcNow
        };

        await _collection.InsertOneAsync(doc, cancellationToken: ct);
        await RefreshAsync(ct);
        _logger.LogInformation("Registered app {AppId} ({Name}, {Env})", doc.AppId, doc.Name, doc.Env);
        return doc;
    }

    /// <summary>
    ///     Renames a registered app. The appId and ingest key are immutable (the appId is derived from
    ///     the key), so only the display name changes. Returns the updated document, or null if no app
    ///     with that appId exists.
    /// </summary>
    public async Task<RegisteredAppDocument?> RenameAsync(string appId, string name, CancellationToken ct)
    {
        var doc = await _collection.FindOneAndUpdateAsync<RegisteredAppDocument>(
            a => a.AppId == appId,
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
    ///     Removes an app from the registry, which immediately invalidates its ingest key (the ingest API
    ///     reads the same cache). Telemetry already persisted is left to age out by retention. Returns
    ///     true if an app was removed.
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
}