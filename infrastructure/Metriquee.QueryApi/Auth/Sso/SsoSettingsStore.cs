using Metriquee.Shared.Retention;
using Metriquee.Shared.Security;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Auth.Sso;

/// <summary>Who may sign in with SSO for the first time.</summary>
public static class SsoNewUsers
{
    /// <summary>Anyone the provider signs in (from an allowed domain, when domains are set) becomes a viewer.</summary>
    public const string Viewer = "viewer";

    /// <summary>Only emails with an open invite; they get the invite's role.</summary>
    public const string InvitedOnly = "invited";

    public static bool IsValid(string? value) => value is Viewer or InvitedOnly;
}

/// <summary>Single sign-on through one OpenID Connect provider (Google, Microsoft Entra, Keycloak, Authentik…).</summary>
public sealed class SsoSettings
{
    [BsonId] public string Id { get; set; } = SsoSettingsStore.DocumentId;
    public bool Enabled { get; set; }

    /// <summary>The button text: "Sign in with {DisplayName}".</summary>
    public string DisplayName { get; set; } = "SSO";

    /// <summary>The issuer URL; discovery is read from {Authority}/.well-known/openid-configuration.</summary>
    public string Authority { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Stored encrypted (<see cref="SecretProtector" />).</summary>
    public string? ClientSecret { get; set; }

    public string NewUsers { get; set; } = SsoNewUsers.InvitedOnly;

    /// <summary>With <see cref="SsoNewUsers.Viewer" />: only these email domains may join (empty: any).</summary>
    public List<string> AllowedDomains { get; set; } = [];

    /// <summary>False: only superadmins may still sign in with a password (the fallback when the provider fails).</summary>
    public bool PasswordForEveryone { get; set; } = true;

    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>The SSO settings, one document in <c>platform_settings</c>; the client secret is encrypted at rest.</summary>
public sealed class SsoSettingsStore(IMongoDatabase database, SecretProtector protector)
{
    public const string DocumentId = "sso";

    private readonly IMongoCollection<SsoSettings> _collection =
        database.GetCollection<SsoSettings>(PlatformSettingsStore.CollectionName);

    /// <summary>The settings with the client secret decrypted; defaults (off) when never saved.</summary>
    public async Task<SsoSettings> GetAsync(CancellationToken ct)
    {
        var doc = await _collection.Find(s => s.Id == DocumentId).FirstOrDefaultAsync(ct) ?? new SsoSettings();
        doc.ClientSecret = protector.Unprotect(doc.ClientSecret);
        return doc;
    }

    public async Task SaveAsync(SsoSettings settings, CancellationToken ct)
    {
        var stored = new SsoSettings
        {
            Enabled = settings.Enabled,
            DisplayName = settings.DisplayName,
            Authority = settings.Authority,
            ClientId = settings.ClientId,
            ClientSecret = protector.Protect(settings.ClientSecret),
            NewUsers = settings.NewUsers,
            AllowedDomains = settings.AllowedDomains,
            PasswordForEveryone = settings.PasswordForEveryone,
            UpdatedAt = settings.UpdatedAt,
            UpdatedBy = settings.UpdatedBy
        };
        await _collection.ReplaceOneAsync(s => s.Id == DocumentId, stored, new ReplaceOptions { IsUpsert = true }, ct);
    }
}
