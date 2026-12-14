using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Metriquee.QueryApi.Auth.Sso;

/// <summary>The person the provider signed in.</summary>
public sealed record OidcIdentity(string Email, string Subject, string? Name);

public sealed class OidcException(string message) : Exception(message);

/// <summary>
///     The OpenID Connect authorization code flow with PKCE against the configured provider: reads its discovery
///     document (cached per authority), builds the authorization URL, exchanges the code and validates the ID token
///     (signature from the provider's keys, issuer, audience, lifetime and nonce).
/// </summary>
public sealed class OidcClient(IHttpClientFactory httpClients)
{
    public const string HttpClientName = "oidc";

    private readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _configs = new();

    public static string NormalizeAuthority(string authority) => authority.Trim().TrimEnd('/');

    /// <summary>HTTPS, except a provider on this machine (a local Keycloak while trying things out).</summary>
    public static bool IsAllowedAuthority(string authority) =>
        Uri.TryCreate(authority, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    public async Task<OpenIdConnectConfiguration> DiscoverAsync(string authority, CancellationToken ct)
    {
        authority = NormalizeAuthority(authority);
        var manager = _configs.GetOrAdd(authority, a =>
            new ConfigurationManager<OpenIdConnectConfiguration>(
                a + "/.well-known/openid-configuration",
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever(httpClients.CreateClient(HttpClientName))
                    { RequireHttps = !a.StartsWith("http://", StringComparison.OrdinalIgnoreCase) }));
        try
        {
            return await manager.GetConfigurationAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _configs.TryRemove(authority, out _);
            throw new OidcException($"Could not read the provider's discovery document: {ex.GetBaseException().Message}");
        }
    }

    public static string CodeChallenge(string verifier) =>
        Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static string RandomValue() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public async Task<string> AuthorizationUrlAsync(SsoSettings settings, string redirectUri, string state,
        string nonce, string verifier, CancellationToken ct)
    {
        var config = await DiscoverAsync(settings.Authority, ct);
        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = settings.ClientId,
            ["redirect_uri"] = redirectUri,
            ["scope"] = "openid email profile",
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = CodeChallenge(verifier),
            ["code_challenge_method"] = "S256"
        };
        return Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(config.AuthorizationEndpoint, query);
    }

    /// <summary>Exchanges the code for tokens and returns who signed in. Throws <see cref="OidcException" />.</summary>
    public async Task<OidcIdentity> RedeemAsync(SsoSettings settings, string code, string redirectUri,
        string verifier, string nonce, CancellationToken ct)
    {
        var config = await DiscoverAsync(settings.Authority, ct);
        using var response = await httpClients.CreateClient(HttpClientName).PostAsync(config.TokenEndpoint,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = redirectUri,
                ["client_id"] = settings.ClientId,
                ["client_secret"] = settings.ClientSecret ?? string.Empty,
                ["code_verifier"] = verifier
            }), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new OidcException($"The provider refused the sign-in code ({(int)response.StatusCode}): {Trim(body)}");

        string? idToken;
        try
        {
            using var json = JsonDocument.Parse(body);
            idToken = json.RootElement.TryGetProperty("id_token", out var t) ? t.GetString() : null;
        }
        catch (JsonException)
        {
            throw new OidcException("The provider's token response is not JSON.");
        }
        if (string.IsNullOrEmpty(idToken)) throw new OidcException("The provider returned no ID token.");

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidIssuer = config.Issuer,
            ValidAudience = settings.ClientId,
            IssuerSigningKeys = config.SigningKeys,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2)
        });
        if (!result.IsValid)
            throw new OidcException($"The ID token is not valid: {result.Exception?.Message ?? "unknown reason"}");

        var claims = result.Claims;
        if (!claims.TryGetValue("nonce", out var n) || n?.ToString() != nonce)
            throw new OidcException("The ID token is not for this sign-in (nonce mismatch).");

        string? Claim(string name) => claims.TryGetValue(name, out var v) ? v?.ToString() : null;
        // Microsoft Entra may carry the address only in preferred_username.
        var email = Claim("email") ?? (Claim("preferred_username") is { } u && u.Contains('@') ? u : null);
        if (string.IsNullOrWhiteSpace(email)) throw new OidcException("The provider did not share an email address.");
        // Providers that send email_verified (Google, Keycloak) must have verified the address.
        if (Claim("email_verified") is { } verified
            && !string.Equals(verified, "true", StringComparison.OrdinalIgnoreCase) && verified != "1")
            throw new OidcException("The provider has not verified this email address.");

        return new OidcIdentity(email.Trim().ToLowerInvariant(), Claim("sub") ?? string.Empty, Claim("name"));
    }

    private static string Trim(string body) => body.Length > 300 ? body[..300] : body;
}
