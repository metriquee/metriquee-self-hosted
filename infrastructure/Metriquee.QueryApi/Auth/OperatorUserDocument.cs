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
    public string Role { get; set; } = OperatorRoles.Viewer;
    public DateTime CreatedAt { get; set; }
}

/// <summary>Global operator roles. The first account created on an instance is the superadmin.</summary>
public static class OperatorRoles
{
    public const string SuperAdmin = "superadmin";
    public const string Viewer = "viewer";
}
