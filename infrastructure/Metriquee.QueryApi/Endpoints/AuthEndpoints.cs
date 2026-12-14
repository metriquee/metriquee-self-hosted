using System.Net.Mail;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Auth.Sso;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Models;
using Microsoft.Extensions.Options;

namespace Metriquee.QueryApi.Endpoints;

public static class AuthEndpoints
{
    // Serializes registrations so two simultaneous requests on an empty instance cannot both become
    // the first (superadmin) account. Registration is rare, so a process-wide lock is enough.
    private static readonly SemaphoreSlim RegisterLock = new(1, 1);

    /// <summary>
    ///     Email/password login for the dashboard. Register, login and link acceptance are NOT behind
    ///     <see cref="OperatorAuthFilter" />: they establish a session and set it as an httpOnly cookie
    ///     (<see cref="SessionCookie" />) that the browser sends on every later API call.
    /// </summary>
    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth");

        // Tells the sign-in screen whether to offer "Create account": open only while the instance has
        // no accounts yet (first-run setup) or when AllowRegistration is set.
        auth.MapGet("/status", async Task<IResult> (
            OperatorUserStore users, IOptions<OperatorAuthSettings> settings, CancellationToken ct) =>
        {
            var hasUsers = await users.AnyAsync(ct);
            return Results.Ok(new AuthStatusResponse(!hasUsers || settings.Value.AllowRegistration, !hasUsers));
        });

        // Only the first account can self-register (it becomes the superadmin); after that registration
        // is closed unless AllowRegistration re-opens it.
        auth.MapPost("/register", async Task<IResult> (
            AuthRequest? request, HttpContext http, OperatorUserStore users, OperatorSessionStore sessions,
            IOptions<OperatorAuthSettings> settings, AuditLog audit, CancellationToken ct) =>
        {
            if (!TryNormalize(request, out var email, out var password, out var error))
                return error;

            await RegisterLock.WaitAsync(ct);
            try
            {
                var isFirst = !await users.AnyAsync(ct);
                if (!isFirst && !settings.Value.AllowRegistration)
                    return ApiResults.Forbidden("Registration is closed. Ask the administrator for an account.");

                if (await users.ExistsAsync(email, ct))
                    return ApiResults.Conflict("An account with that email already exists.");

                var role = isFirst ? OperatorRoles.SuperAdmin : OperatorRoles.Viewer;
                await users.CreateAsync(email, PasswordHasher.Hash(password), role, ct);
                await audit.WriteAsync(http, AuditActions.Registered, email, new Dictionary<string, string?> { ["role"] = role },
                    actor: email);
            }
            finally
            {
                RegisterLock.Release();
            }

            return await SignInAsync(http, sessions, email, ct);
        });

        auth.MapPost("/login", async Task<IResult> (
            AuthRequest? request, HttpContext http, OperatorUserStore users, OperatorSessionStore sessions,
            LoginThrottle throttle, SsoSettingsStore sso, AuditLog audit, CancellationToken ct) =>
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                return ApiResults.Unauthorized("Invalid email or password.");

            var email = request.Email.Trim().ToLowerInvariant();
            if (throttle.TryAttempt(http, email) is { } wait)
                return TooManyAttempts(http, wait, "Too many sign-in attempts. Wait a minute and try again.");

            var user = await users.FindAsync(email, ct);
            Task Failed(string reason) => audit.WriteAsync(http, AuditActions.LoginFailed, email,
                new Dictionary<string, string?> { ["reason"] = reason }, actor: user is null ? null : email);
            if (user?.LockedUntil is { } lockedUntil && lockedUntil > DateTime.UtcNow)
            {
                await Failed("account locked");
                return Locked(http, lockedUntil);
            }

            // A generic message avoids leaking which emails exist, the main enumeration concern.
            if (user is null || !PasswordHasher.Verify(request.Password, user.PasswordHash))
            {
                await Failed(user is null ? "no such account" : "wrong password");
                if (user is not null && await users.RecordFailedLoginAsync(email, LoginThrottle.MaxFailures,
                        DateTime.UtcNow + LoginThrottle.LockDuration, ct) is { } lockEnd)
                    return Locked(http, lockEnd);
                return ApiResults.Unauthorized("Invalid email or password.");
            }
            if (user.Disabled)
            {
                await Failed("account deactivated");
                return ApiResults.Forbidden("This account is deactivated. Ask a superadmin to reactivate it.");
            }

            // With SSO on and password sign-in kept for superadmins only, everyone else uses the provider.
            if (user.Role != OperatorRoles.SuperAdmin && await sso.GetAsync(ct) is { Enabled: true, PasswordForEveryone: false } s)
            {
                await Failed("password sign-in is off");
                return ApiResults.Forbidden($"Sign in with {s.DisplayName} instead.");
            }

            await users.ResetFailedLoginsAsync(email, ct);
            await audit.WriteAsync(http, AuditActions.Login, email, new Dictionary<string, string?> { ["method"] = "password" },
                actor: email);
            return await SignInAsync(http, sessions, email, ct);
        });

        // Who is signed in and with which role; the dashboard shows or hides actions by it.
        auth.MapGet("/me", (HttpContext http) =>
        {
            var op = http.RequireOperator();
            return Results.Ok(new MeResponse(op.Email, op.Role));
        }).AddEndpointFilter<OperatorAuthFilter>();

        // An invite or password-reset link: the dashboard shows who it is for before asking for a password.
        auth.MapGet("/invites/{token}", async Task<IResult> (
            string token, OperatorInviteStore invites, CancellationToken ct) =>
        {
            var invite = await invites.FindOpenAsync(token, ct);
            return invite is null
                ? ApiResults.NotFound("This link is invalid, was already used, or has expired.")
                : Results.Ok(new InviteInfoResponse(invite.Kind, invite.Email, invite.Role, invite.ExpiresAt));
        });

        // Accepting an invite creates the account with the invited role; a password-reset link sets a new
        // password and ends every other session of that account. Either way the link works once and the
        // browser is signed in.
        auth.MapPost("/invites/{token}/accept", async Task<IResult> (
            string token, AcceptInviteRequest? request, HttpContext http, OperatorInviteStore invites,
            OperatorUserStore users, OperatorSessionStore sessions, AuditLog audit, CancellationToken ct) =>
        {
            if (PasswordRules.Check(request?.Password) is { } problem)
                return ApiResults.BadRequest(problem);
            const string gone = "This link is invalid, was already used, or has expired.";

            var invite = await invites.FindOpenAsync(token, ct);
            if (invite is null) return ApiResults.NotFound(gone);

            var existing = await users.FindAsync(invite.Email, ct);
            if (invite.Kind == OperatorInviteKinds.Invite && existing is not null)
                return ApiResults.Conflict("An account with this email already exists.");
            if (invite.Kind == OperatorInviteKinds.PasswordReset && existing is null)
                return ApiResults.NotFound(gone);
            if (existing is { Disabled: true })
                return ApiResults.Forbidden("This account is deactivated. Ask a superadmin to reactivate it.");
            if (!await invites.ConsumeAsync(token, ct)) return ApiResults.NotFound(gone);

            var hash = PasswordHasher.Hash(request!.Password);
            if (invite.Kind == OperatorInviteKinds.Invite)
            {
                await users.CreateAsync(invite.Email, hash, invite.Role, ct);
                await audit.WriteAsync(http, AuditActions.InviteAccepted, invite.Email,
                    new Dictionary<string, string?> { ["role"] = invite.Role, ["invitedBy"] = invite.CreatedBy }, actor: invite.Email);
            }
            else
            {
                await users.SetPasswordAsync(invite.Email, hash, ct);
                await sessions.RevokeAllForAsync(invite.Email, ct);
                await audit.WriteAsync(http, AuditActions.PasswordReset, invite.Email,
                    new Dictionary<string, string?> { ["linkBy"] = invite.CreatedBy }, actor: invite.Email);
            }

            return await SignInAsync(http, sessions, invite.Email, ct);
        });

        // Changing the password needs the current one and signs out every other session.
        auth.MapPost("/password", async Task<IResult> (
            ChangePasswordRequest? request, HttpContext http, OperatorUserStore users, OperatorSessionStore sessions,
            AuditLog audit, CancellationToken ct) =>
        {
            var op = http.RequireOperator();
            if (request is null || string.IsNullOrEmpty(request.CurrentPassword))
                return ApiResults.BadRequest("Field 'currentPassword' is required.");
            if (PasswordRules.Check(request.NewPassword) is { } problem)
                return ApiResults.BadRequest(problem);

            var user = await users.FindAsync(op.Email, ct);
            if (user is null || !PasswordHasher.Verify(request.CurrentPassword, user.PasswordHash))
                return ApiResults.BadRequest("The current password is not correct.");

            await users.SetPasswordAsync(op.Email, PasswordHasher.Hash(request.NewPassword), ct);
            await sessions.RevokeAllForAsync(op.Email, ct, keepId: op.SessionId);
            await audit.WriteAsync(http, AuditActions.PasswordChanged, op.Email);
            return Results.NoContent();
        }).AddEndpointFilter<OperatorAuthFilter>().AddEndpointFilter<SessionOnlyFilter>();

        // The signed-in operator's own sessions: where they are signed in, and a way to end them.
        auth.MapGet("/sessions", async Task<IResult> (
            HttpContext http, OperatorSessionStore sessions, CancellationToken ct) =>
        {
            var op = http.RequireOperator();
            var list = await sessions.ListForAsync(op.Email, ct);
            return Results.Ok(list.Select(s => new SessionView(s.Id, s.UserAgent, s.Ip, s.CreatedAt, s.LastSeenAt,
                s.ExpiresAt, s.Id == op.SessionId)).ToList());
        }).AddEndpointFilter<OperatorAuthFilter>().AddEndpointFilter<SessionOnlyFilter>();

        auth.MapDelete("/sessions/{id}", async Task<IResult> (
            string id, HttpContext http, OperatorSessionStore sessions, AuditLog audit, CancellationToken ct) =>
        {
            var op = http.RequireOperator();
            if (!await sessions.RevokeByIdAsync(op.Email, id, ct)) return ApiResults.NotFound("No such session.");
            await audit.WriteAsync(http, AuditActions.SessionsRevoked, op.Email,
                new Dictionary<string, string?> { ["session"] = id });
            return Results.NoContent();
        }).AddEndpointFilter<OperatorAuthFilter>().AddEndpointFilter<SessionOnlyFilter>();

        // Sign out everywhere, this browser included.
        auth.MapDelete("/sessions", async Task<IResult> (
            HttpContext http, OperatorSessionStore sessions, AuditLog audit, CancellationToken ct) =>
        {
            await sessions.RevokeAllForAsync(http.RequireOperator().Email, ct);
            await audit.WriteAsync(http, AuditActions.SessionsRevoked, http.RequireOperator().Email,
                new Dictionary<string, string?> { ["session"] = "all" });
            SessionCookie.Clear(http);
            return Results.NoContent();
        }).AddEndpointFilter<OperatorAuthFilter>().AddEndpointFilter<SessionOnlyFilter>();

        // Personal API tokens: scripts call the Query API as their owner with "Authorization: Bearer". Managed
        // from a signed-in browser only; the raw token is returned once.
        auth.MapGet("/tokens", async Task<IResult> (HttpContext http, ApiTokenStore tokens, CancellationToken ct) =>
        {
            var list = await tokens.ListForAsync(http.RequireOperator().Email, ct);
            return Results.Ok(list.Select(ToView).ToList());
        }).AddEndpointFilter<OperatorAuthFilter>().AddEndpointFilter<SessionOnlyFilter>();

        auth.MapPost("/tokens", async Task<IResult> (
            CreateApiTokenRequest? request, HttpContext http, ApiTokenStore tokens, AuditLog audit,
            CancellationToken ct) =>
        {
            var op = http.RequireOperator();
            var name = request?.Name?.Trim();
            if (string.IsNullOrEmpty(name)) return ApiResults.BadRequest("Field 'name' is required.");
            if (name.Length > ApiTokenStore.MaxNameLength)
                return ApiResults.BadRequest($"The name can be at most {ApiTokenStore.MaxNameLength} characters.");
            if (request!.ExpiresInDays is { } days && !ApiTokenStore.AllowedDays.Contains(days))
                return ApiResults.BadRequest("'expiresInDays' must be 30, 90, 365 or left out (never expires).");
            if (await tokens.CountForAsync(op.Email, ct) >= ApiTokenStore.MaxPerUser)
                return ApiResults.Conflict($"You already have {ApiTokenStore.MaxPerUser} tokens; revoke one first.");

            var (doc, token) = await tokens.CreateAsync(op.Email, name, request.ReadOnly, request.ExpiresInDays, ct);
            await audit.WriteAsync(http, AuditActions.TokenCreated, op.Email, new Dictionary<string, string?>
            {
                ["token"] = name,
                ["access"] = doc.ReadOnly ? "read-only" : op.Role,
                ["expires"] = doc.ExpiresAt?.ToString("yyyy-MM-dd") ?? "never"
            });
            return Results.Ok(new CreatedApiTokenResponse(ToView(doc), token));
        }).AddEndpointFilter<OperatorAuthFilter>().AddEndpointFilter<SessionOnlyFilter>();

        auth.MapDelete("/tokens/{id}", async Task<IResult> (
            string id, HttpContext http, ApiTokenStore tokens, AuditLog audit, CancellationToken ct) =>
        {
            var op = http.RequireOperator();
            var revoked = await tokens.RevokeAsync(op.Email, id, ct);
            if (revoked is null) return ApiResults.NotFound("No such token.");
            await audit.WriteAsync(http, AuditActions.TokenRevoked, op.Email,
                new Dictionary<string, string?> { ["token"] = revoked.Name });
            return Results.NoContent();
        }).AddEndpointFilter<OperatorAuthFilter>().AddEndpointFilter<SessionOnlyFilter>();

        auth.MapPost("/logout", async Task<IResult> (
            HttpContext http, OperatorSessionStore sessions, AuditLog audit, CancellationToken ct) =>
        {
            if (SessionCookie.Read(http.Request) is { } token)
            {
                if (await sessions.ResolveAsync(token, ct) is { } session)
                    await audit.WriteAsync(http, AuditActions.Logout, session.Email, actor: session.Email);
                await sessions.RevokeAsync(token, ct);
            }
            SessionCookie.Clear(http);
            return Results.NoContent();
        });

        return app;
    }

    private static async Task<IResult> SignInAsync(HttpContext http, OperatorSessionStore sessions, string email,
        CancellationToken ct)
    {
        var (token, expiresAt) = await sessions.CreateAsync(email, http, ct);
        SessionCookie.Write(http, token, sessions.MaxLifetime);
        return Results.Ok(new AuthResponse(email, expiresAt));
    }

    private static ApiTokenView ToView(ApiTokenDocument t) =>
        new(t.Id, t.Name, t.ReadOnly, t.CreatedAt, t.ExpiresAt, t.LastUsedAt);

    private static IResult Locked(HttpContext http, DateTime lockedUntil) =>
        TooManyAttempts(http, lockedUntil - DateTime.UtcNow,
            $"Too many wrong passwords. This account is locked for {LoginThrottle.LockDuration.TotalMinutes:0} minutes; " +
            "a superadmin can also send a password-reset link.");

    private static IResult TooManyAttempts(HttpContext http, TimeSpan wait, string detail)
    {
        http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString();
        return Results.Problem(detail, statusCode: StatusCodes.Status429TooManyRequests, title: "Too Many Requests");
    }

    private static bool TryNormalize(AuthRequest? request, out string email, out string password, out IResult error)
    {
        email = string.Empty;
        password = string.Empty;
        error = ApiResults.BadRequest("Email and password are required.");

        if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return false;

        email = request.Email.Trim().ToLowerInvariant();
        password = request.Password;

        if (!MailAddress.TryCreate(email, out _))
        {
            error = ApiResults.BadRequest("Enter a valid email address.");
            return false;
        }

        if (PasswordRules.Check(password) is { } problem)
        {
            error = ApiResults.BadRequest(problem);
            return false;
        }

        return true;
    }
}
