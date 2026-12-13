namespace Metriquee.Shared.Contracts;

/// <summary>
///     Published by the query API to the <c>app-registry</c> exchange whenever the set of valid ingest
///     keys changes. It carries no key: a receiver reloads the registry from Mongo, so the message only
///     says "something changed, refresh now".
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

    /// <summary>An app was deleted; all of its ingest keys stop working.</summary>
    public const string AppDeleted = "app-deleted";

    // Key-level changes (a new key for an existing app, a revoked key) arrive with multi-key apps (1.1)
    // and use the same message.
    public const string KeyCreated = "key-created";
    public const string KeyRevoked = "key-revoked";
}
