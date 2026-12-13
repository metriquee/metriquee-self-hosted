using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     A dashboard operator account. The (lowercased) email is the natural unique key, so duplicate
///     accounts are rejected by Mongo's _id uniqueness. The password is never stored in clear —
///     only its PBKDF2 hash (see <see cref="PasswordHasher" />).
/// </summary>
public sealed class OperatorUserDocument
{
    [BsonId] public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = OperatorRoles.Viewer;
    public DateTime CreatedAt { get; set; }

    /// <summary>A deactivated account cannot sign in, and its sessions were ended when it was deactivated.</summary>
    public bool Disabled { get; set; }

    /// <summary>Wrong passwords in a row since the last successful sign-in or lock.</summary>
    public int FailedLogins { get; set; }

    /// <summary>Sign-in is refused until this time after too many wrong passwords.</summary>
    public DateTime? LockedUntil { get; set; }
}

/// <summary>
///     The three global roles, lowest first. Every role can read everything; <see cref="Admin" /> also
///     manages apps, keys, alerts and the exception workflow; <see cref="SuperAdmin" /> also manages users
///     and roles. The first account on an instance is a superadmin, and the last superadmin can be neither
///     removed nor demoted.
/// </summary>
public static class OperatorRoles
{
    public const string Viewer = "viewer";
    public const string Admin = "admin";
    public const string SuperAdmin = "superadmin";

    public static readonly string[] All = [Viewer, Admin, SuperAdmin];

    public static bool IsValid(string? role) => role is not null && All.Contains(role, StringComparer.Ordinal);

    /// <summary>True when <paramref name="role" /> grants at least what <paramref name="required" /> grants.</summary>
    public static bool Satisfies(string role, string required) => Rank(role) >= Rank(required);

    private static int Rank(string role) => Array.IndexOf(All, role);
}
