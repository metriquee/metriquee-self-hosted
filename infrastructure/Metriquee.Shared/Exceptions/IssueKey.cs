using System.Security.Cryptography;
using System.Text;

namespace Metriquee.Shared.Exceptions;

/// <summary>
///     The stable identity of an exception <em>issue</em>: all occurrences in one app with the same
///     <see cref="ExceptionFingerprint" />. It is the <c>_id</c> of <c>exception_issues</c>, the
///     <c>IssueKey</c> of each occurrence, and the group id the query API and the dashboard use.
/// </summary>
public static class IssueKey
{
    public static string Compute(string appId, string type, string message, string? stackTrace,
        string? language = null) =>
        Compute(appId, ExceptionFingerprint.Compute(type, message, stackTrace, language));

    public static string Compute(string appId, string fingerprint)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{appId}\n{fingerprint}"));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }

    /// <summary>True for a value shaped like a key (32 lowercase hex characters).</summary>
    public static bool IsWellFormed(string? value) =>
        value is { Length: 32 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
