using Metriquee.Shared.Apps;

namespace Metriquee.QueryApi.Apps;

public sealed record RegisteredApp(string AppId, string Name, string ApiKey);

/// <summary>
///     Maps the non-secret, URL-safe <c>appId</c> to the raw ingest API key used to scope queries.
///     The appId is a truncated SHA-256 of the key, so the secret never appears in URLs or responses.
///     Apps are created from the dashboard (<c>POST /api/apps</c>) and persisted to the shared
///     <see cref="RegisteredAppStore" /> (Mongo <c>app_registry</c>); this resolves entirely from that
///     registry — there is no static app configuration.
/// </summary>
public sealed class AppRegistry(RegisteredAppStore store)
{
    /// <summary>All apps in the persisted registry.</summary>
    public IReadOnlyCollection<RegisteredApp> All =>
        store.Snapshot.Select(d => new RegisteredApp(d.AppId, d.Name, d.ApiKey)).ToList();

    public bool TryResolve(string appId, out RegisteredApp app)
    {
        var doc = store.ByAppId(appId);
        if (doc is not null)
        {
            app = new RegisteredApp(doc.AppId, doc.Name, doc.ApiKey);
            return true;
        }

        app = null!;
        return false;
    }

    public static string ComputeAppId(string apiKey)
    {
        return AppId.Compute(apiKey);
    }
}