using System.Net.Mail;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Auth.Sso;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.Shared.Security;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     Single sign-on with one OpenID Connect provider (authorization code flow with PKCE). The sign-in screen asks
///     <c>GET /api/auth/sso</c> whether to show the button; the browser then goes to <c>/api/auth/sso/start</c>, the
///     provider, and back to <c>/api/auth/sso/callback</c>, which sets the usual session cookie and sends it to the
///     dashboard (with <c>?sso_error=</c> when the sign-in failed). Superadmins configure it under Settings.
/// </summary>
public static class SsoEndpoints
{
    public const string CallbackPath = "/api/auth/sso/callback";

    public static WebApplication MapSsoEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth/sso");

        auth.MapGet("", async (SsoSettingsStore store, CancellationToken ct) =>
        {
            var s = await store.GetAsync(ct);
            return Results.Ok(new SsoStatusResponse(s.Enabled, s.Enabled ? s.DisplayName : null));
        });

        auth.MapGet("/start", async (HttpContext http, SsoSettingsStore store, SsoLoginStore logins, OidcClient oidc,
            CancellationToken ct) =>
        {
            var settings = await store.GetAsync(ct);
            if (!settings.Enabled) return Fail("Single sign-on is not turned on.");

            var login = new SsoLoginDocument
            {
                State = OidcClient.RandomValue(),
                Binding = OidcClient.RandomValue(),
                Nonce = OidcClient.RandomValue(),
                Verifier = OidcClient.RandomValue(),
                RedirectUri = CallbackUrl(http),
                ExpiresAt = DateTime.UtcNow + SsoLoginStore.Lifetime
            };
            string url;
            try
            {
                url = await oidc.AuthorizationUrlAsync(settings, login.RedirectUri, login.State, login.Nonce,
                    login.Verifier, ct);
            }
            catch (OidcException ex)
            {
                return Fail(ex.Message);
            }

            await logins.SaveAsync(login, ct);
            // Lax, not Strict: the provider sends the browser back with a cross-site top-level GET.
            http.Response.Cookies.Append(SsoLoginStore.CookieName, login.Binding, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = http.Request.IsHttps,
                Path = "/api/auth/sso",
                Expires = DateTimeOffset.UtcNow + SsoLoginStore.Lifetime,
                IsEssential = true
            });
            return Results.Redirect(url);
        });

        auth.MapGet("/callback", async (HttpContext http, string? code, string? state, string? error,
            string? error_description, SsoSettingsStore store, SsoLoginStore logins, OidcClient oidc,
            OperatorUserStore users, OperatorInviteStore invites, OperatorSessionStore sessions, AuditLog audit,
            CancellationToken ct) =>
        {
            var binding = http.Request.Cookies[SsoLoginStore.CookieName];
            http.Response.Cookies.Delete(SsoLoginStore.CookieName, new CookieOptions { Path = "/api/auth/sso" });

            var settings = await store.GetAsync(ct);
            if (!settings.Enabled) return Fail("Single sign-on is not turned on.");
            if (!string.IsNullOrEmpty(error)) return Fail($"The provider ended the sign-in: {error_description ?? error}");
            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state)) return Fail("The sign-in response is incomplete.");

            var login = await logins.TakeAsync(state, ct);
            if (login is null || string.IsNullOrEmpty(binding) || login.Binding != binding)
                return Fail("This sign-in has expired or was started in another browser. Try again.");

            OidcIdentity identity;
            try
            {
                identity = await oidc.RedeemAsync(settings, code, login.RedirectUri, login.Verifier, login.Nonce, ct);
            }
            catch (OidcException ex)
            {
                return Fail(ex.Message);
            }

            async Task<IResult> Refuse(string reason, string message)
            {
                await audit.WriteAsync(http, AuditActions.LoginFailed, identity.Email,
                    new Dictionary<string, string?> { ["reason"] = reason, ["method"] = "sso" });
                return Fail(message);
            }

            var user = await users.FindAsync(identity.Email, ct);
            if (user is { Disabled: true })
                return await Refuse("account deactivated", "This account is deactivated. Ask a superadmin to reactivate it.");

            if (user is null)
            {
                if (settings.NewUsers == SsoNewUsers.InvitedOnly)
                {
                    var invite = await invites.FindOpenForEmailAsync(OperatorInviteKinds.Invite, identity.Email, ct);
                    if (invite is null || !await invites.ConsumeByIdAsync(invite.Id, ct))
                        return await Refuse("not invited",
                            $"{identity.Email} has no account here. Ask a superadmin to invite you.");
                    await users.CreateAsync(identity.Email, string.Empty, invite.Role, ct);
                    await audit.WriteAsync(http, AuditActions.InviteAccepted, identity.Email,
                        new Dictionary<string, string?>
                            { ["role"] = invite.Role, ["invitedBy"] = invite.CreatedBy, ["method"] = "sso" },
                        actor: identity.Email);
                }
                else
                {
                    if (!DomainAllowed(identity.Email, settings.AllowedDomains))
                        return await Refuse("domain not allowed",
                            $"Accounts from {identity.Email.Split('@')[1]} cannot join this instance.");
                    await users.CreateAsync(identity.Email, string.Empty, OperatorRoles.Viewer, ct);
                    await audit.WriteAsync(http, AuditActions.Registered, identity.Email,
                        new Dictionary<string, string?> { ["role"] = OperatorRoles.Viewer, ["method"] = "sso" },
                        actor: identity.Email);
                }
            }

            await audit.WriteAsync(http, AuditActions.Login, identity.Email,
                new Dictionary<string, string?> { ["method"] = "sso", ["provider"] = settings.DisplayName },
                actor: identity.Email);
            var (token, _) = await sessions.CreateAsync(identity.Email, http, ct);
            SessionCookie.Write(http, token, sessions.MaxLifetime);
            return Results.Redirect("/");
        });

        // Settings → Single sign-on (superadmins).
        var settingsGroup = app.MapGroup("/api/settings/sso")
            .AddEndpointFilter<OperatorAuthFilter>()
            .RequireRole(OperatorRoles.SuperAdmin);

        settingsGroup.MapGet("", async (HttpContext http, SsoSettingsStore store, CancellationToken ct) =>
            Results.Ok(ToView(await store.GetAsync(ct), http)));

        settingsGroup.MapPut("", async Task<IResult> (SsoSettingsRequest? request, HttpContext http,
            SsoSettingsStore store, OidcClient oidc, AuditLog audit, CancellationToken ct) =>
        {
            if (request is null) return ApiResults.BadRequest("A body is required.");
            var current = await store.GetAsync(ct);

            var authority = OidcClient.NormalizeAuthority(request.Authority ?? string.Empty);
            var clientId = request.ClientId?.Trim() ?? string.Empty;
            // The masked value the dashboard shows means "keep the stored secret".
            var secret = request.ClientSecret is null || request.ClientSecret == SecretProtector.Mask(current.ClientSecret)
                ? current.ClientSecret
                : request.ClientSecret.Trim();
            var newUsers = request.NewUsers ?? SsoNewUsers.InvitedOnly;
            var domains = (request.AllowedDomains ?? [])
                .Select(d => d.Trim().TrimStart('@').ToLowerInvariant()).Where(d => d.Length > 0).Distinct().ToList();

            if (!SsoNewUsers.IsValid(newUsers)) return ApiResults.BadRequest("'newUsers' must be 'viewer' or 'invited'.");
            if (domains.Any(d => !MailAddress.TryCreate("x@" + d, out _)))
                return ApiResults.BadRequest("Each allowed domain must look like example.com.");
            if (request.Enabled)
            {
                if (!OidcClient.IsAllowedAuthority(authority))
                    return ApiResults.BadRequest("The issuer URL must be an https:// address (http only for localhost).");
                if (clientId.Length == 0) return ApiResults.BadRequest("The client ID is required.");
                if (string.IsNullOrEmpty(secret)) return ApiResults.BadRequest("The client secret is required.");
                try
                {
                    await oidc.DiscoverAsync(authority, ct);
                }
                catch (OidcException ex)
                {
                    return ApiResults.BadRequest(ex.Message);
                }
            }

            var saved = new SsoSettings
            {
                Enabled = request.Enabled,
                DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? "SSO" : request.DisplayName.Trim(),
                Authority = authority,
                ClientId = clientId,
                ClientSecret = secret,
                NewUsers = newUsers,
                AllowedDomains = domains,
                PasswordForEveryone = request.PasswordForEveryone,
                UpdatedAt = DateTime.UtcNow,
                UpdatedBy = http.RequireOperator().Email
            };
            await store.SaveAsync(saved, ct);
            await audit.WriteAsync(http, AuditActions.SsoSettingsChanged, authority, new Dictionary<string, string?>
            {
                ["enabled"] = saved.Enabled ? "yes" : "no",
                ["newUsers"] = saved.NewUsers,
                ["domains"] = domains.Count == 0 ? "any" : string.Join(", ", domains),
                ["passwordSignIn"] = saved.PasswordForEveryone ? "everyone" : "superadmins only",
                ["secretChanged"] = secret != current.ClientSecret ? "yes" : "no"
            });
            return Results.Ok(ToView(saved, http));
        });

        return app;
    }

    /// <summary>The callback URL to register at the provider, as this request reached the API.</summary>
    public static string CallbackUrl(HttpContext http) =>
        $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}{CallbackPath}";

    public static bool DomainAllowed(string email, IReadOnlyCollection<string> domains) =>
        domains.Count == 0 || domains.Contains(email[(email.LastIndexOf('@') + 1)..], StringComparer.OrdinalIgnoreCase);

    private static IResult Fail(string message) =>
        Results.Redirect("/?sso_error=" + Uri.EscapeDataString(message));

    private static SsoSettingsView ToView(SsoSettings s, HttpContext http) => new(s.Enabled, s.DisplayName,
        s.Authority, s.ClientId, SecretProtector.Mask(s.ClientSecret), s.NewUsers, s.AllowedDomains,
        s.PasswordForEveryone, CallbackUrl(http), s.UpdatedAt, s.UpdatedBy);
}
