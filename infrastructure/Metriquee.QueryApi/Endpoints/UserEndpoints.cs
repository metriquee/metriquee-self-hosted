using System.Net.Mail;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Mcp;
using Metriquee.QueryApi.Models;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     Settings → Users: superadmins invite people with a one-time link, change roles, deactivate and delete
///     accounts. Nothing here may leave the instance without an active superadmin.
/// </summary>
public static class UserEndpoints
{
    public static WebApplication MapUserEndpoints(this WebApplication app)
    {
        var users = app.MapGroup("/api/users")
            .AddEndpointFilter<OperatorAuthFilter>()
            .RequireRole(OperatorRoles.SuperAdmin);

        users.MapGet("/", async Task<IResult> (
            OperatorUserStore store, OperatorInviteStore invites, CancellationToken ct) =>
        {
            var accounts = await store.ListAsync(ct);
            var open = await invites.ListOpenAsync(OperatorInviteKinds.Invite, ct);
            return Results.Ok(new UsersResponse(
                accounts.Select(u => new OperatorUserView(u.Email, u.Role, u.Disabled, u.CreatedAt)).ToList(),
                open.Select(i => new PendingInviteView(i.Id, i.Email, i.Role, i.CreatedBy, i.CreatedAt, i.ExpiresAt))
                    .ToList()));
        });

        // A 72-hour link that works once. A newer invite for the same email replaces the older one.
        users.MapPost("/invites", async Task<IResult> (
            CreateInviteRequest? request, HttpContext http, OperatorUserStore store, OperatorInviteStore invites,
            AuditLog audit, CancellationToken ct) =>
        {
            var email = request?.Email?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(email) || !MailAddress.TryCreate(email, out _))
                return ApiResults.BadRequest("Enter a valid email address.");
            if (!OperatorRoles.IsValid(request!.Role))
                return ApiResults.BadRequest($"Role must be one of: {string.Join(", ", OperatorRoles.All)}.");
            if (await store.ExistsAsync(email, ct))
                return ApiResults.Conflict("An account with this email already exists.");

            var (invite, token) = await invites.CreateAsync(
                OperatorInviteKinds.Invite, email, request.Role, http.RequireOperator().Email, ct);
            await audit.WriteAsync(http, AuditActions.UserInvited, email,
                new Dictionary<string, string?> { ["role"] = request.Role });
            return Results.Ok(new CreatedLinkResponse(invite.Id, invite.Kind, invite.Email, invite.Role,
                invite.ExpiresAt, token));
        });

        users.MapDelete("/invites/{id}", async Task<IResult> (string id, HttpContext http, OperatorInviteStore invites,
            AuditLog audit, CancellationToken ct) =>
        {
            if (!await invites.CancelAsync(id, ct)) return ApiResults.NotFound("No open invite with that id.");
            await audit.WriteAsync(http, AuditActions.InviteCancelled, id);
            return Results.NoContent();
        });

        // A forgotten password: a 1-hour link that sets a new one. Metriquee sends no email, so the
        // superadmin passes the link on.
        users.MapPost("/{email}/reset-link", async Task<IResult> (
            string email, HttpContext http, OperatorUserStore store, OperatorInviteStore invites,
            AuditLog audit, CancellationToken ct) =>
        {
            var user = await store.FindAsync(email.Trim().ToLowerInvariant(), ct);
            if (user is null) return ApiResults.NotFound("No account with that email.");

            var (link, token) = await invites.CreateAsync(
                OperatorInviteKinds.PasswordReset, user.Email, user.Role, http.RequireOperator().Email, ct);
            await audit.WriteAsync(http, AuditActions.ResetLinkCreated, user.Email);
            return Results.Ok(new CreatedLinkResponse(link.Id, link.Kind, link.Email, link.Role, link.ExpiresAt, token));
        });

        users.MapPatch("/{email}", async Task<IResult> (
            string email, UpdateUserRequest? request, HttpContext http, OperatorUserStore store,
            OperatorSessionStore sessions, AuditLog audit, CancellationToken ct) =>
        {
            if (request is null || (request.Role is null && request.Disabled is null))
                return ApiResults.BadRequest("Send 'role' and/or 'disabled'.");
            if (request.Role is not null && !OperatorRoles.IsValid(request.Role))
                return ApiResults.BadRequest($"Role must be one of: {string.Join(", ", OperatorRoles.All)}.");

            email = email.Trim().ToLowerInvariant();
            try
            {
                var before = await store.FindAsync(email, ct);
                var user = await store.UpdateAsync(email, request.Role, request.Disabled, ct);
                if (user is null) return ApiResults.NotFound("No account with that email.");

                if (before is not null && before.Role != user.Role)
                    await audit.WriteAsync(http, AuditActions.RoleChanged, email,
                        new Dictionary<string, string?> { ["from"] = before.Role, ["to"] = user.Role });
                if (before is not null && before.Disabled != user.Disabled)
                    await audit.WriteAsync(http, user.Disabled ? AuditActions.UserDeactivated : AuditActions.UserReactivated,
                        email);

                // A deactivated account is signed out everywhere at once.
                if (user.Disabled) await sessions.RevokeAllForAsync(email, ct);
                return Results.Ok(new OperatorUserView(user.Email, user.Role, user.Disabled, user.CreatedAt));
            }
            catch (LastSuperAdminException ex)
            {
                return ApiResults.Conflict(ex.Message);
            }
        });

        users.MapDelete("/{email}", async Task<IResult> (
            string email, HttpContext http, OperatorUserStore store, OperatorSessionStore sessions,
            ApiTokenStore tokens, McpOAuthStore mcp, AuditLog audit, CancellationToken ct) =>
        {
            email = email.Trim().ToLowerInvariant();
            if (email == http.RequireOperator().Email)
                return ApiResults.Conflict("You cannot delete your own account.");

            try
            {
                if (!await store.DeleteAsync(email, ct)) return ApiResults.NotFound("No account with that email.");
                await sessions.RevokeAllForAsync(email, ct);
                await tokens.RevokeAllForAsync(email, ct);
                await mcp.RevokeAllForAsync(email, ct);
                await audit.WriteAsync(http, AuditActions.UserDeleted, email);
                return Results.NoContent();
            }
            catch (LastSuperAdminException ex)
            {
                return ApiResults.Conflict(ex.Message);
            }
        });

        return app;
    }
}
