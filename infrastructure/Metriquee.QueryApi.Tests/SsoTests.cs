using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Auth.Sso;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace Metriquee.QueryApi.Tests;

/// <summary>SSO against a fake OpenID Connect provider that answers the Query API's back-channel calls.</summary>
[Collection(MongoCollectionFixture.Name)]
public class SsoTests(MongoFixture mongo)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Authority = "https://idp.test";

    [SkippableFact]
    public async Task Sso_signs_in_invited_people_or_viewers_from_allowed_domains_and_checks_state_nonce_and_pkce()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        var idp = new FakeIdp();
        var db = "test_" + Guid.NewGuid().ToString("N");
        await using var factory = new QueryApiFactory(mongo.ConnectionString, db, configureServices: services =>
            services.AddHttpClient(OidcClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => idp));
        var raw = new MongoClient(mongo.ConnectionString).GetDatabase(db);

        HttpClient Browser() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var admin = Browser();
        (await admin.PostAsJsonAsync("/api/auth/register", new AuthRequest("operator@test.local", "test-password")))
            .EnsureSuccessStatusCode();

        Assert.False((await admin.GetFromJsonAsync<SsoStatusResponse>("/api/auth/sso", Json))!.Enabled);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/settings/sso",
            new { enabled = true, authority = "http://idp.test", clientId = "metriquee", clientSecret = "s3cret" })).StatusCode);

        var saved = await admin.PutAsJsonAsync("/api/settings/sso", new
        {
            enabled = true, displayName = "Corp ID", authority = Authority + "/", clientId = "metriquee",
            clientSecret = "s3cret", newUsers = "invited"
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var view = (await admin.GetFromJsonAsync<SsoSettingsView>("/api/settings/sso", Json))!;
        Assert.Equal(Authority, view.Authority);
        Assert.NotEqual("s3cret", view.ClientSecret);
        Assert.EndsWith("/api/auth/sso/callback", view.RedirectUri);
        var stored = await raw.GetCollection<BsonDocument>("platform_settings").Find(new BsonDocument("_id", "sso")).SingleAsync();
        Assert.StartsWith("enc:v1:", stored["ClientSecret"].AsString);
        Assert.Equal("Corp ID", (await Browser().GetFromJsonAsync<SsoStatusResponse>("/api/auth/sso", Json))!.DisplayName);

        // Saving with the masked secret keeps the real one.
        (await admin.PutAsJsonAsync("/api/settings/sso", new
        {
            enabled = true, displayName = "Corp ID", authority = Authority, clientId = "metriquee",
            clientSecret = view.ClientSecret, newUsers = "invited"
        })).EnsureSuccessStatusCode();

        async Task<(HttpClient Browser, string Location)> SignIn(string email, Action<FakeIdp.Grant>? tamper = null,
            Func<string, string>? stateFor = null)
        {
            var browser = Browser();
            var start = await browser.GetAsync("/api/auth/sso/start");
            Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
            var authorize = start.Headers.Location!;
            Assert.StartsWith(Authority + "/authorize", authorize.ToString());
            var q = QueryHelpers.ParseQuery(authorize.Query);
            Assert.Equal("S256", q["code_challenge_method"]);
            var code = idp.Authorize(email, q["nonce"]!, q["code_challenge"]!, tamper);
            var state = stateFor?.Invoke(q["state"]!) ?? q["state"]!;
            var callback = await browser.GetAsync($"/api/auth/sso/callback?code={code}&state={Uri.EscapeDataString(state)}");
            Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
            return (browser, Uri.UnescapeDataString(callback.Headers.Location!.ToString()));
        }

        // Invited-only: an unknown email is refused, an invited one joins with the invite's role.
        var (_, refused) = await SignIn("alice@corp.test");
        Assert.Contains("sso_error=alice@corp.test has no account here", refused);
        (await admin.PostAsJsonAsync("/api/users/invites", new { email = "bob@corp.test", role = "admin" })).EnsureSuccessStatusCode();
        var (bob, landed) = await SignIn("bob@corp.test");
        Assert.Equal("/", landed);
        var me = (await bob.GetFromJsonAsync<MeResponse>("/api/auth/me", Json))!;
        Assert.Equal(("bob@corp.test", "admin"), (me.Email, me.Role));
        var (bobAgain, _) = await SignIn("bob@corp.test"); // an existing account signs in again
        Assert.Equal(HttpStatusCode.OK, (await bobAgain.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/settings/sso")).StatusCode);

        // The flow's checks: state from another sign-in, a wrong nonce, a wrong PKCE verifier, unverified email.
        Assert.Contains("sso_error=This sign-in has expired", (await SignIn("bob@corp.test", stateFor: _ => "forged")).Location);
        Assert.Contains("nonce mismatch", (await SignIn("bob@corp.test", g => g.Nonce = "other")).Location);
        Assert.Contains("refused the sign-in code", (await SignIn("bob@corp.test", g => g.Challenge = "x")).Location);
        Assert.Contains("not verified", (await SignIn("bob@corp.test", g => g.EmailVerified = false)).Location);
        Assert.Contains("not valid", (await SignIn("bob@corp.test", g => g.Audience = "someone-else")).Location);

        // Viewer mode with a domain list: corp.test joins as a viewer, other domains do not.
        (await admin.PutAsJsonAsync("/api/settings/sso", new
        {
            enabled = true, displayName = "Corp ID", authority = Authority, clientId = "metriquee",
            newUsers = "viewer", allowedDomains = new[] { "@Corp.test" }, passwordForEveryone = false
        })).EnsureSuccessStatusCode();
        var (carol, _) = await SignIn("carol@corp.test");
        Assert.Equal("viewer", (await carol.GetFromJsonAsync<MeResponse>("/api/auth/me", Json))!.Role);
        Assert.Contains("other.test cannot join", (await SignIn("dave@other.test")).Location);

        // Password sign-in kept for superadmins only.
        var link = (await (await admin.PostAsJsonAsync("/api/users/invites", new { email = "pw@corp.test", role = "viewer" }))
            .Content.ReadFromJsonAsync<CreatedLinkResponse>(Json))!;
        (await Browser().PostAsJsonAsync($"/api/auth/invites/{link.Token}/accept", new { password = "viewer-password" }))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Browser().PostAsJsonAsync("/api/auth/login", new AuthRequest("pw@corp.test", "viewer-password"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Browser().PostAsJsonAsync("/api/auth/login", new AuthRequest("operator@test.local", "test-password"))).StatusCode);
        // An account created by SSO has no password to sign in with.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Browser().PostAsJsonAsync("/api/auth/login", new AuthRequest("carol@corp.test", ""))).StatusCode);

        var audit = (await admin.GetFromJsonAsync<Paged<AuditEntryView>>(
            "/api/system/audit?from=" + Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(-1).ToString("o")) + "&limit=200", Json))!;
        Assert.Contains(audit.Items, e => e.Action == AuditActions.Login && e.Details!["method"] == "sso" && e.Actor == "bob@corp.test");
        Assert.Contains(audit.Items, e => e.Action == AuditActions.LoginFailed && e.Details!["reason"] == "not invited");
        Assert.Contains(audit.Items, e => e.Action == AuditActions.SsoSettingsChanged);
        Assert.Contains(audit.Items, e => e.Action == AuditActions.Registered && e.Target == "carol@corp.test");
    }

    /// <summary>A minimal OpenID Connect provider: discovery, keys and the token endpoint.</summary>
    private sealed class FakeIdp : HttpMessageHandler
    {
        private readonly RSA _rsa = RSA.Create(2048);
        private readonly ConcurrentDictionary<string, Grant> _grants = new();

        public sealed class Grant
        {
            public required string Email { get; set; }
            public required string Nonce { get; set; }
            public required string Challenge { get; set; }
            public bool EmailVerified { get; set; } = true;
            public string Audience { get; set; } = "metriquee";
        }

        public string Authorize(string email, string nonce, string challenge, Action<Grant>? tamper)
        {
            var grant = new Grant { Email = email, Nonce = nonce, Challenge = challenge };
            tamper?.Invoke(grant);
            var code = Guid.NewGuid().ToString("N");
            _grants[code] = grant;
            return code;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/.well-known/openid-configuration")
                return JsonResponse(new Dictionary<string, object>
                {
                    ["issuer"] = Authority,
                    ["authorization_endpoint"] = Authority + "/authorize",
                    ["token_endpoint"] = Authority + "/token",
                    ["jwks_uri"] = Authority + "/jwks",
                    ["response_types_supported"] = new[] { "code" },
                    ["subject_types_supported"] = new[] { "public" },
                    ["id_token_signing_alg_values_supported"] = new[] { "RS256" }
                });
            if (path == "/jwks")
            {
                var p = _rsa.ExportParameters(false);
                return JsonResponse(new
                {
                    keys = new[]
                    {
                        new
                        {
                            kty = "RSA", use = "sig", alg = "RS256", kid = "k1",
                            n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent)
                        }
                    }
                });
            }
            if (path == "/token")
            {
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
                if (form["client_secret"] != "s3cret" || !_grants.TryRemove(form["code"]!, out var grant))
                    return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":\"invalid_grant\"}") };
                var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!)));
                if (challenge != grant.Challenge)
                    return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":\"invalid_grant\"}") };

                var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
                {
                    Issuer = Authority,
                    Audience = grant.Audience,
                    Expires = DateTime.UtcNow.AddMinutes(5),
                    Claims = new Dictionary<string, object>
                    {
                        ["sub"] = "sub-" + grant.Email, ["email"] = grant.Email,
                        ["email_verified"] = grant.EmailVerified, ["nonce"] = grant.Nonce
                    },
                    SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = "k1" },
                        SecurityAlgorithms.RsaSha256)
                });
                return JsonResponse(new { access_token = "at", token_type = "Bearer", id_token = token });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage JsonResponse(object body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
    }
}
