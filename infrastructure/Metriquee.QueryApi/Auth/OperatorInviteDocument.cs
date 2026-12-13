using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     A one-time link a superadmin hands to someone: an <see cref="OperatorInviteKinds.Invite" /> lets them
///     create their account with the given role, a <see cref="OperatorInviteKinds.PasswordReset" /> lets an
///     existing user set a new password. Only the SHA-256 hash of the link's token is stored. Expired
///     documents are removed by a TTL index on <see cref="ExpiresAt" />.
/// </summary>
public sealed class OperatorInviteDocument
{
    [BsonId] public string TokenHash { get; set; } = string.Empty;

    /// <summary>Public id for listing and cancelling; not usable as the token.</summary>
    public string Id { get; set; } = string.Empty;

    public string Kind { get; set; } = OperatorInviteKinds.Invite;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = OperatorRoles.Viewer;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

public static class OperatorInviteKinds
{
    public const string Invite = "invite";
    public const string PasswordReset = "password-reset";
}
