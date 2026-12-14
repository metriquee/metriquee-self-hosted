using Metriquee.Shared.Apps;

namespace Metriquee.QueryApi.Apps;

public sealed record RegisteredApp(string AppId, string Name, string Env, DateTime CreatedAt, string Status);

/// <summary>
///     The apps this instance knows: exactly the persisted registry (<see cref="RegisteredAppStore" />, Mongo
///     <c>app_registry</c>). Apps are created from the dashboard (<c>POST /api/apps</c>); every read is scoped
///     by the app's fixed <c>appId</c>, which is also what each stored event carries.
/// </summary>
public sealed class AppRegistry(RegisteredAppStore store)
{
    /// <summary>Every registered app, including ones being deleted (the app list shows their progress).</summary>
    public IReadOnlyCollection<RegisteredApp> All => store.Snapshot.Select(Map).ToList();

    /// <summary>Resolves an app for reads and settings; an app being deleted no longer resolves.</summary>
    public bool TryResolve(string appId, out RegisteredApp app)
    {
        var doc = store.ByAppId(appId);
        var found = doc is not null && !doc.IsDeleting;
        app = found ? Map(doc!) : null!;
        return found;
    }

    private static RegisteredApp Map(RegisteredAppDocument d) => new(d.AppId, d.Name, d.Env, d.CreatedAt, d.Status);
}
