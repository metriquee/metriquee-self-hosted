namespace Metriquee.QueryApi.Auth;

/// <summary>
///     The authenticated operator for the current request. <see cref="OperatorAuthFilter" /> resolves it from
///     the session and the account (so a role change applies to the very next request) and stashes it in
///     <c>HttpContext.Items</c>, so handlers behind the filter can attribute writes and check the role.
///     <see cref="Via" /> names the AI assistant that acts for the operator, for the audit log.
/// </summary>
public sealed record OperatorContext(string Email, string Role, string SessionId, string? TokenName = null,
    string? Via = null)
{
    public const string ItemsKey = "metriquee.operator";
}

public static class OperatorContextExtensions
{
    /// <summary>The operator resolved by the auth filter, or null on unauthenticated routes.</summary>
    public static OperatorContext? GetOperator(this HttpContext http)
    {
        return http.Items.TryGetValue(OperatorContext.ItemsKey, out var value) ? value as OperatorContext : null;
    }

    /// <summary>
    ///     The operator on a route behind <see cref="OperatorAuthFilter" /> (guaranteed present there).
    ///     Throws if called on an unauthenticated route, which is a wiring bug, not a runtime input error.
    /// </summary>
    public static OperatorContext RequireOperator(this HttpContext http)
    {
        return http.GetOperator()
               ?? throw new InvalidOperationException(
                   "No authenticated operator on this request; is the route behind OperatorAuthFilter?");
    }
}
