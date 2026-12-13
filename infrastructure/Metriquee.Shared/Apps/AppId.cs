using System.Security.Cryptography;
using System.Text;

namespace Metriquee.Shared.Apps;

/// <summary>
///     Identity of a registered app and its ingest keys. An app has a fixed <c>appId</c> (a GUID chosen at
///     registration) and any number of ingest keys. A key is stored only as its SHA-256 hash plus a short
///     display prefix, so the registry never holds a usable secret: the full key is shown once, when it
///     is created.
/// </summary>
public static class AppId
{
    /// <summary>A new app id: a GUID in its 32-hex-digit form, safe in URLs and document ids.</summary>
    public static string New() => Guid.CreateVersion7().ToString("N");
}

public static class IngestKeys
{
    /// <summary>Characters of the key kept as its display prefix, e.g. <c>mq_live_3f9a</c>.</summary>
    public const int PrefixLength = 12;

    /// <summary>A new key id, unique within the registry.</summary>
    public static string NewKeyId() => Guid.CreateVersion7().ToString("N");

    /// <summary>A new raw ingest key: <c>mq_live_</c> for prod apps, <c>mq_test_</c> otherwise, then 40 hex digits.</summary>
    public static string Generate(string env)
    {
        var prefix = string.Equals(env, "prod", StringComparison.OrdinalIgnoreCase) ? "mq_live_" : "mq_test_";
        return prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();
    }

    /// <summary>The stored form of a key: lowercase hex SHA-256 of its UTF-8 bytes.</summary>
    public static string Hash(string rawKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawKey))).ToLowerInvariant();

    /// <summary>The part of a key that may be shown again after creation.</summary>
    public static string Prefix(string rawKey) =>
        rawKey.Length <= PrefixLength ? rawKey : rawKey[..PrefixLength];
}
