namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Operator authentication for the query API: requires a valid login session issued by
///     <see cref="OperatorSessionStore" /> (the dashboard's email/password flow), carried in the
///     <see cref="SessionCookie" />. This is intentionally separate from the ingest <c>X-Api-Key</c> — an
///     ingest key cannot read dashboard data.
/// </summary>
public sealed class OperatorAuthFilter(OperatorSessionStore sessions, OperatorUserStore users) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var presented = SessionCookie.Read(context.HttpContext.Request);
        if (presented is null) return Results.Unauthorized();

        var session = await sessions.ResolveAsync(presented, context.HttpContext.RequestAborted);

        if (session is null) return Results.Unauthorized();

        // Read the account on every request, so a role change or removal applies at once.
        var user = await users.FindAsync(session.Email, context.HttpContext.RequestAborted);
        if (user is null || user.Disabled) return Results.Unauthorized();

        // Surface the authenticated operator so handlers can attribute writes and check roles.
        context.HttpContext.Items[OperatorContext.ItemsKey] = new OperatorContext(user.Email, user.Role, session.Id);
        return await next(context);
    }
}
