using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     A persisted login session. Only the SHA-256 hash of the opaque bearer token is stored (the raw
///     token is shown once, to the client), so a database leak cannot be replayed as a session. The
///     hash is the _id, making validation lookups index-backed. <see cref="Id" /> is a separate public
///     handle, so the session list can name a session without exposing anything that signs in.
/// </summary>
public sealed class OperatorSessionDocument
{
    [BsonId] public string TokenHash { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? UserAgent { get; set; }
    public string? Ip { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

/// <summary>The session behind a request: who it belongs to and its public id.</summary>
public sealed record OperatorSession(string Id, string Email);
