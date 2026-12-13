using System.Net.Mail;
using Metriquee.QueryApi.Auth;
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
    ///     Email/password login for the dashboard. These routes are intentionally NOT behind
    ///     <see cref="OperatorAuthFilter" /> (register/login establish a session; logout revokes the
    ///     presented one). On success they return an opaque bearer token the client sends as
    ///     <c>Authorization: Bearer</c> on every subsequent API call.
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
            IOptions<OperatorAuthSettings> settings, CancellationToken ct) =>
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
            }
            finally
            {
                RegisterLock.Release();
            }

            var (token, expiresAt) = await sessions.CreateAsync(email, http, ct);
            return Results.Ok(new AuthResponse(token, email, expiresAt));
        });

        auth.MapPost("/login", async Task<IResult> (
            AuthRequest? request, HttpContext http, OperatorUserStore users, OperatorSessionStore sessions,
            LoginThrottle throttle, CancellationToken ct) =>
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                return ApiResults.Unauthorized("Invalid email or password.");

            var email = request.Email.Trim().ToLowerInvariant();
            if (throttle.TryAttempt(http, email) is { } wait)
                return TooManyAttempts(http, wait, "Too many sign-in attempts. Wait a minute and try again.");

            var user = await users.FindAsync(email, ct);
            if (user?.LockedUntil is { } lockedUntil && lockedUntil > DateTime.UtcNow)
                return Locked(http, lockedUntil);

            // A generic message avoids leaking which emails exist, the main enumeration concern.
            if (user is null || !PasswordHasher.Verify(request.Password, user.PasswordHash))
            {
                if (user is not null && await users.RecordFailedLoginAsync(email, LoginThrottle.MaxFailures,
                        DateTime.UtcNow + LoginThrottle.LockDuration, ct) is { } lockEnd)
                    return Locked(http, lockEnd);
                return ApiResults.Unauthorized("Invalid email or password.");
            }
            if (user.Disabled)
                return ApiResults.Forbidden("This account is deactivated. Ask a superadmin to reactivate it.");

            await users.ResetFailedLoginsAsync(email, ct);
            var (token, expiresAt) = await sessions.CreateAsync(email, http, ct);
            return Results.Ok(new AuthResponse(token, email, expiresAt));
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
            OperatorUserStore users, OperatorSessionStore sessions, CancellationToken ct) =>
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
            }
            else
            {
                await users.SetPasswordAsync(invite.Email, hash, ct);
                await sessions.RevokeAllForAsync(invite.Email, ct);
            }

            var (sessionToken, expiresAt) = await sessions.CreateAsync(invite.Email, http, ct);
            return Results.Ok(new AuthResponse(sessionToken, invite.Email, expiresAt));
        });

        // Changing the password needs the current one and signs out every other session.
        auth.MapPost("/password", async Task<IResult> (
            ChangePasswordRequest? request, HttpContext http, OperatorUserStore users, OperatorSessionStore sessions,
            CancellationToken ct) =>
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
            return Results.NoContent();
        }).AddEndpointFilter<OperatorAuthFilter>();

        // The signed-in operator's own sessions: where they are signed in, and a way to end them.
        auth.MapGet("/sessions", async Task<IResult> (
            HttpContext http, OperatorSessionStore sessions, CancellationToken ct) =>
        {
            var op = http.RequireOperator();
            var list = await sessions.ListForAsync(op.Email, ct);
            return Results.Ok(list.Select(s => new SessionView(s.Id, s.UserAgent, s.Ip, s.CreatedAt, s.LastSeenAt,
                s.ExpiresAt, s.Id == op.SessionId)).ToList());
        }).AddEndpointFilter<OperatorAuthFilter>();

        auth.MapDelete("/sessions/{id}", async Task<IResult> (
            string id, HttpContext http, OperatorSessionStore sessions, CancellationToken ct) =>
        {
            var op = http.RequireOperator();
            return await sessions.RevokeByIdAsync(op.Email, id, ct)
                ? Results.NoContent()
                : ApiResults.NotFound("No such session.");
        }).AddEndpointFilter<OperatorAuthFilter>();

        // Sign out everywhere, this browser included.
        auth.MapDelete("/sessions", async Task<IResult> (
            HttpContext http, OperatorSessionStore sessions, CancellationToken ct) =>
        {
            await sessions.RevokeAllForAsync(http.RequireOperator().Email, ct);
            return Results.NoContent();
        }).AddEndpointFilter<OperatorAuthFilter>();

        auth.MapPost("/logout", async Task<IResult> (
            HttpContext http, OperatorSessionStore sessions, CancellationToken ct) =>
        {
            const string prefix = "Bearer ";
            var header = http.Request.Headers.Authorization.ToString();
            if (header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                await sessions.RevokeAsync(header[prefix.Length..].Trim(), ct);

            return Results.NoContent();
        });

        return app;
    }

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
