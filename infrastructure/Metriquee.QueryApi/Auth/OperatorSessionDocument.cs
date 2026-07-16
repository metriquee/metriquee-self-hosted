using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     A persisted login session. Only the SHA-256 hash of the opaque bearer token is stored (the raw
///     token is shown once, to the client), so a database leak cannot be replayed as a session. The
///     hash is the _id, making validation lookups index-backed.
/// </summary>
public sealed class OperatorSessionDocument
{
    [BsonId] public string TokenHash { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}
