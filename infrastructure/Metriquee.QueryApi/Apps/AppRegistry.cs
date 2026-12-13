using Metriquee.Shared.Apps;

namespace Metriquee.QueryApi.Apps;

public sealed record RegisteredApp(string AppId, string Name, string Env, DateTime CreatedAt);

/// <summary>
///     The apps this instance knows: exactly the persisted registry (<see cref="RegisteredAppStore" />, Mongo
///     <c>app_registry</c>). Apps are created from the dashboard (<c>POST /api/apps</c>); every read is scoped
///     by the app's fixed <c>appId</c>, which is also what each stored event carries.
/// </summary>
public sealed class AppRegistry(RegisteredAppStore store)
{
    public IReadOnlyCollection<RegisteredApp> All => store.Snapshot.Select(Map).ToList();

    public bool TryResolve(string appId, out RegisteredApp app)
    {
        var doc = store.ByAppId(appId);
        app = doc is null ? null! : Map(doc);
        return doc is not null;
    }

    private static RegisteredApp Map(RegisteredAppDocument d) => new(d.AppId, d.Name, d.Env, d.CreatedAt);
}
