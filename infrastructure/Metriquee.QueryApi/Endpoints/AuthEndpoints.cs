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
            AuthRequest? request, OperatorUserStore users, OperatorSessionStore sessions,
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

            var (token, expiresAt) = await sessions.CreateAsync(email, ct);
            return Results.Ok(new AuthResponse(token, email, expiresAt));
        });

        auth.MapPost("/login", async Task<IResult> (
            AuthRequest? request, OperatorUserStore users, OperatorSessionStore sessions, CancellationToken ct) =>
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                return ApiResults.Unauthorized("Invalid email or password.");

            var email = request.Email.Trim().ToLowerInvariant();
            var user = await users.FindAsync(email, ct);

            // Verify even when the user is missing? Not needed here — a generic message avoids leaking
            // which emails exist, which is the main enumeration concern.
            if (user is null || !PasswordHasher.Verify(request.Password, user.PasswordHash))
                return ApiResults.Unauthorized("Invalid email or password.");
            if (user.Disabled)
                return ApiResults.Forbidden("This account is deactivated. Ask a superadmin to reactivate it.");

            var (token, expiresAt) = await sessions.CreateAsync(email, ct);
            return Results.Ok(new AuthResponse(token, email, expiresAt));
        });

        // Who is signed in and with which role; the dashboard shows or hides actions by it.
        auth.MapGet("/me", (HttpContext http) =>
        {
            var op = http.RequireOperator();
            return Results.Ok(new MeResponse(op.Email, op.Role));
        }).AddEndpointFilter<OperatorAuthFilter>();

        // An invite link: the dashboard shows who it is for before asking for a password.
        auth.MapGet("/invites/{token}", async Task<IResult> (
            string token, OperatorInviteStore invites, CancellationToken ct) =>
        {
            var invite = await invites.FindOpenAsync(token, ct);
            return invite is null
                ? ApiResults.NotFound("This link is invalid, was already used, or has expired.")
                : Results.Ok(new InviteInfoResponse(invite.Kind, invite.Email, invite.Role, invite.ExpiresAt));
        });

        // Accepting an invite creates the account with the invited role and signs it in. The link works once.
        auth.MapPost("/invites/{token}/accept", async Task<IResult> (
            string token, AcceptInviteRequest? request, OperatorInviteStore invites, OperatorUserStore users,
            OperatorSessionStore sessions, CancellationToken ct) =>
        {
            if (PasswordRules.Check(request?.Password) is { } problem)
                return ApiResults.BadRequest(problem);

            var invite = await invites.FindOpenAsync(token, ct);
            if (invite is null || invite.Kind != OperatorInviteKinds.Invite)
                return ApiResults.NotFound("This link is invalid, was already used, or has expired.");
            if (await users.ExistsAsync(invite.Email, ct))
                return ApiResults.Conflict("An account with this email already exists.");
            if (!await invites.ConsumeAsync(token, ct))
                return ApiResults.NotFound("This link is invalid, was already used, or has expired.");

            await users.CreateAsync(invite.Email, PasswordHasher.Hash(request!.Password), invite.Role, ct);
            var (sessionToken, expiresAt) = await sessions.CreateAsync(invite.Email, ct);
            return Results.Ok(new AuthResponse(sessionToken, invite.Email, expiresAt));
        });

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
