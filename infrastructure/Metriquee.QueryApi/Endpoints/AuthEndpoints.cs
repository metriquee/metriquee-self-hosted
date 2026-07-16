using System.Net.Mail;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;

namespace Metriquee.QueryApi.Endpoints;

public static class AuthEndpoints
{
    /// <summary>
    ///     Email/password login for the dashboard. These routes are intentionally NOT behind
    ///     <see cref="OperatorAuthFilter" /> (register/login establish a session; logout revokes the
    ///     presented one). On success they return an opaque bearer token the client sends as
    ///     <c>Authorization: Bearer</c> on every subsequent API call.
    /// </summary>
    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth");

        auth.MapPost("/register", async Task<IResult> (
            AuthRequest? request, OperatorUserStore users, OperatorSessionStore sessions, CancellationToken ct) =>
        {
            if (!TryNormalize(request, out var email, out var password, out var error))
                return error;

            if (await users.ExistsAsync(email, ct))
                return ApiResults.Conflict("An account with that email already exists.");

            await users.CreateAsync(email, PasswordHasher.Hash(password), ct);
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

            var (token, expiresAt) = await sessions.CreateAsync(email, ct);
            return Results.Ok(new AuthResponse(token, email, expiresAt));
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

        if (password.Length < 8)
        {
            error = ApiResults.BadRequest("Password must be at least 8 characters.");
            return false;
        }

        return true;
    }
}
