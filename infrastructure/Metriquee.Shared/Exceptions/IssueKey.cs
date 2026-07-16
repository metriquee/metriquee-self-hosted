using System.Security.Cryptography;
using System.Text;

namespace Metriquee.Shared.Exceptions;

/// <summary>
///     Derives the stable identity of an exception <em>issue</em> — the persistent, app-scoped grouping
///     of all occurrences sharing the same exception <c>type</c> + <c>message</c>. Used as the
///     <c>_id</c> of the <c>exception_issues</c> collection. The worker computes it when upserting issue
///     state on ingest; the query API computes the same value to look up / mutate an issue from its
///     public group id. Both sides must agree on the hash, hence this shared helper.
/// </summary>
public static class IssueKey
{
    public static string Compute(string apiKey, string type, string message)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{apiKey}\n{type}\n{message}"));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }
}
