namespace Metriquee.QueryApi.Models;

/// <summary>
///     Length limits on request fields, enforced by <c>AddValidation()</c> (400 with per-field errors). The
///     dashboard puts the same numbers on its inputs as <c>maxLength</c>.
/// </summary>
public static class InputLimits
{
    public const int Name = 100;
    public const int Comment = 5000;
    public const int Url = 2048;
    public const int Email = 254;
    public const int Secret = 1024;

    /// <summary>Identifiers and enum-like values: type, role, severity, status, env.</summary>
    public const int Short = 64;

    public const int MaxHeaders = 20;
    public const int HeaderName = 100;
}
