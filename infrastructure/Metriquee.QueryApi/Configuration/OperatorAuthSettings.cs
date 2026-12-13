namespace Metriquee.QueryApi.Configuration;

/// <summary>
///     Settings for the email/password operator login. Operators authenticate by exchanging credentials
///     for a session token (see Metriquee.QueryApi.Endpoints.AuthEndpoints); this governs how long an
///     issued session stays valid.
/// </summary>
public sealed class OperatorAuthSettings
{
    public const string SectionName = "OperatorAuth";

    /// <summary>How long an issued login session stays valid. Default 30 days (env: OperatorAuth__SessionTtlHours).</summary>
    public int SessionTtlHours { get; init; } = 720;

    /// <summary>
    ///     Keeps <c>POST /api/auth/register</c> open after the first account exists. Off by default: the
    ///     first account becomes the superadmin and registration closes; further operators are created
    ///     by the superadmin (env: OperatorAuth__AllowRegistration).
    /// </summary>
    public bool AllowRegistration { get; init; }
}
