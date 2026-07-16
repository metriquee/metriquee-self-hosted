namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Operator authentication for the query API: requires a valid login session token issued by
///     <see cref="OperatorSessionStore" /> (the dashboard's email/password flow), presented as
///     <c>Authorization: Bearer &lt;token&gt;</c>. This is intentionally separate from the ingest
///     <c>X-Api-Key</c> — an ingest key cannot read dashboard data.
/// </summary>
public sealed class OperatorAuthFilter(OperatorSessionStore sessions) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var header = context.HttpContext.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";

        if (string.IsNullOrEmpty(header) || !header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return Results.Unauthorized();

        var presented = header[prefix.Length..].Trim();
        var email = await sessions.ResolveAsync(presented, context.HttpContext.RequestAborted);

        if (email is null) return Results.Unauthorized();

        // Surface the authenticated operator so handlers can attribute writes (see OperatorContext).
        context.HttpContext.Items[OperatorContext.ItemsKey] = new OperatorContext(email);
        return await next(context);
    }
}
