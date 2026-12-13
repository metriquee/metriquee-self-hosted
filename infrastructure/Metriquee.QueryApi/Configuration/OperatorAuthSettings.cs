namespace Metriquee.QueryApi.Configuration;

/// <summary>
///     Settings for the email/password operator login. Operators authenticate by exchanging credentials
///     for a session token (see Metriquee.QueryApi.Endpoints.AuthEndpoints); this governs how long an
///     issued session stays valid.
/// </summary>
public sealed class OperatorAuthSettings
{
    public const string SectionName = "OperatorAuth";

    /// <summary>A session ends after this long without a request. Default 24 hours (env: OperatorAuth__IdleTimeoutHours).</summary>
    public int IdleTimeoutHours { get; init; } = 24;

    /// <summary>A session ends this long after sign-in, active or not. Default 7 days (env: OperatorAuth__MaxLifetimeHours).</summary>
    public int MaxLifetimeHours { get; init; } = 168;

    /// <summary>
    ///     Keeps <c>POST /api/auth/register</c> open after the first account exists. Off by default: the
    ///     first account becomes the superadmin and registration closes; further operators are created
    ///     by the superadmin (env: OperatorAuth__AllowRegistration).
    /// </summary>
    public bool AllowRegistration { get; init; }
}
