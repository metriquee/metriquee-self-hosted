using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Metriquee.Shared.Security;

public sealed class SecretsSettings
{
    public const string SectionName = "Secrets";

    /// <summary>32-byte key as 64 hex characters or base64 (env: Secrets__EncryptionKey, from SECRETS_ENCRYPTION_KEY).</summary>
    public string? EncryptionKey { get; init; }
}

/// <summary>
///     Encrypts stored secrets (alert bot tokens, webhook signing secrets and header values) with AES-256-GCM
///     under the instance key from <c>.env</c>. Stored form: <c>enc:v1:</c> + base64(nonce | ciphertext | tag).
///     A database dump alone therefore reveals no secret. A value without the prefix is read as it is.
/// </summary>
public sealed class SecretProtector
{
    public const string Prefix = "enc:v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] Aad = "metriquee-secret"u8.ToArray();

    private readonly byte[] _key;

    public SecretProtector(IOptions<SecretsSettings> options)
    {
        if (!TryParseKey(options.Value.EncryptionKey, out _key))
            throw new InvalidOperationException(KeyProblem);
    }

    public const string KeyProblem =
        "Secrets:EncryptionKey (SECRETS_ENCRYPTION_KEY in .env) must be a 32-byte key: 64 hex characters " +
        "(openssl rand -hex 32) or base64.";

    public static bool TryParseKey(string? value, out byte[] key)
    {
        key = [];
        if (string.IsNullOrWhiteSpace(value)) return false;
        value = value.Trim();
        try
        {
            key = value.Length == 64 ? Convert.FromHexString(value) : Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            return false;
        }

        return key.Length == 32;
    }

    public string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain) || plain.StartsWith(Prefix, StringComparison.Ordinal)) return plain;

        var data = Encoding.UTF8.GetBytes(plain);
        var output = new byte[NonceSize + data.Length + TagSize];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, data, output.AsSpan(NonceSize, data.Length), output.AsSpan(NonceSize + data.Length), Aad);
        return Prefix + Convert.ToBase64String(output);
    }

    public string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored) || !stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;

        var input = Convert.FromBase64String(stored[Prefix.Length..]);
        if (input.Length < NonceSize + TagSize) throw new CryptographicException("Stored secret is too short.");
        var length = input.Length - NonceSize - TagSize;
        var plain = new byte[length];
        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(input.AsSpan(0, NonceSize), input.AsSpan(NonceSize, length),
                input.AsSpan(NonceSize + length), plain, Aad);
        }
        catch (CryptographicException ex)
        {
            throw new CryptographicException(
                "A stored secret could not be decrypted. Was SECRETS_ENCRYPTION_KEY changed?", ex);
        }

        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>How a secret is shown by default: <c>••••abcd</c> (the last 4 characters of longer values).</summary>
    public static string? Mask(string? value) => value switch
    {
        null or "" => null,
        { Length: > 8 } => "••••" + value[^4..],
        _ => "••••"
    };
}
