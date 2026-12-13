namespace Metriquee.Shared.Contracts;

/// <summary>
///     Published by the query API to the <c>app-registry</c> exchange whenever the set of valid ingest
///     keys, or an app setting the ingest API serves, changes. It carries no key: a receiver reloads the
///     registry from Mongo, so the message only says "something changed, refresh now".
/// </summary>
public sealed record AppRegistryChanged
{
    public required string AppId { get; init; }

    /// <summary>One of <see cref="AppRegistryChanges" />.</summary>
    public required string Change { get; init; }

    public required DateTimeOffset ChangedAt { get; init; }
}

public static class AppRegistryChanges
{
    /// <summary>An app was created together with its first ingest key.</summary>
    public const string AppCreated = "app-created";

    /// <summary>An app is being deleted; all of its ingest keys stop working at once.</summary>
    public const string AppDeleted = "app-deleted";

    /// <summary>A new ingest key was added to an existing app.</summary>
    public const string KeyCreated = "key-created";
    /// <summary>An ingest key was revoked; it stops working at once.</summary>
    public const string KeyRevoked = "key-revoked";

    /// <summary>An app setting the ingest API serves (such as the log-level rules) changed.</summary>
    public const string SettingsChanged = "settings-changed";
}
