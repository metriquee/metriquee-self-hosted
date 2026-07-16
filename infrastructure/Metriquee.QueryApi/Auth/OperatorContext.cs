namespace Metriquee.QueryApi.Auth;

/// <summary>
///     The authenticated operator for the current request. <see cref="OperatorAuthFilter" /> resolves it
///     from the bearer session token and stashes it in <c>HttpContext.Items</c> so handlers behind the
///     filter can attribute writes (e.g. exception assignee / updatedBy, alert-channel ownership, audit).
///     The email is the operator's natural id (see <see cref="OperatorUserDocument" />).
/// </summary>
public sealed record OperatorContext(string Email)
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
