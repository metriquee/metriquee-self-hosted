using Metriquee.QueryApi.Common;
using Microsoft.Net.Http.Headers;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Operator authentication for the query API: a valid login session issued by
///     <see cref="OperatorSessionStore" /> (the dashboard's email/password flow), carried in the
///     <see cref="SessionCookie" />, or a personal API token (<see cref="ApiTokenStore" />) in
///     <c>Authorization: Bearer</c>. This is intentionally separate from the ingest <c>X-Api-Key</c> — an
///     ingest key cannot read dashboard data.
/// </summary>
public sealed class OperatorAuthFilter(OperatorSessionStore sessions, OperatorUserStore users, ApiTokenStore tokens)
    : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var ct = http.RequestAborted;

        OperatorContext? op;
        if (BearerToken(http.Request) is { } bearer)
        {
            var token = await tokens.ResolveAsync(bearer, ct);
            if (token is null) return Results.Unauthorized();

            var owner = await users.FindAsync(token.Email, ct);
            if (owner is null || owner.Disabled) return Results.Unauthorized();

            // A read-only token reads as a viewer and changes nothing.
            if (token.ReadOnly && !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method))
                return ApiResults.Forbidden("This API token is read-only.");

            op = new OperatorContext(owner.Email, token.ReadOnly ? OperatorRoles.Viewer : owner.Role,
                "token:" + token.Id, token.Name);
        }
        else
        {
            var presented = SessionCookie.Read(http.Request);
            if (presented is null) return Results.Unauthorized();

            var session = await sessions.ResolveAsync(presented, ct);
            if (session is null) return Results.Unauthorized();

            // Read the account on every request, so a role change or removal applies at once.
            var user = await users.FindAsync(session.Email, ct);
            if (user is null || user.Disabled) return Results.Unauthorized();
            op = new OperatorContext(user.Email, user.Role, session.Id);
        }

        // Surface the authenticated operator so handlers can attribute writes and check roles.
        http.Items[OperatorContext.ItemsKey] = op;
        return await next(context);
    }

    internal static string? BearerToken(HttpRequest request)
    {
        var header = request.Headers[HeaderNames.Authorization].ToString();
        const string scheme = "Bearer ";
        return header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) && header.Length > scheme.Length
            ? header[scheme.Length..].Trim()
            : null;
    }
}

/// <summary>
///     Routes that manage the account itself (password, sessions, API tokens) are for a signed-in browser only:
///     an API token cannot mint more tokens or change the password.
/// </summary>
public sealed class SessionOnlyFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.RequireOperator().TokenName is not null)
            return ApiResults.Forbidden("Sign in to the dashboard for this; API tokens cannot use it.");
        return await next(context);
    }
}
