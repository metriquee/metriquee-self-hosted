using System.Security.Cryptography;
using System.Text;

namespace Metriquee.Shared.Apps;

/// <summary>
///     Derives the non-secret, URL-safe <c>appId</c> from a raw ingest API key (truncated SHA-256),
///     and generates new ingest keys for app registration. Shared by the ingest API (key validation)
///     and the query API (appId resolution) so both sides agree on the hash.
/// </summary>
public static class AppId
{
    public static string Compute(string apiKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(apiKey));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public static string GenerateApiKey(string env)
    {
        var prefix = string.Equals(env, "prod", StringComparison.OrdinalIgnoreCase) ? "mq_live_" : "mq_test_";
        return prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();
    }
}