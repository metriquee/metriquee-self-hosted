using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     A dashboard operator account. The (lowercased) email is the natural unique key, so duplicate
///     registrations are rejected by Mongo's _id uniqueness. The password is never stored in clear —
///     only its PBKDF2 hash (see <see cref="PasswordHasher" />).
/// </summary>
public sealed class OperatorUserDocument
{
    [BsonId] public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
