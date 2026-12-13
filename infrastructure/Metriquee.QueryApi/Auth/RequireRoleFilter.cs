using Metriquee.QueryApi.Common;

namespace Metriquee.QueryApi.Auth;

/// <summary>Rejects the request with 403 unless the operator's role is at least the required one.</summary>
public sealed class RequireRoleFilter(string requiredRole) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var op = context.HttpContext.RequireOperator();
        if (!OperatorRoles.Satisfies(op.Role, requiredRole))
            return ApiResults.Forbidden($"This action needs the {requiredRole} role.");

        return await next(context);
    }
}

public static class RequireRoleExtensions
{
    /// <summary>Only operators with at least <paramref name="role" /> may call this route (others get 403).</summary>
    public static TBuilder RequireRole<TBuilder>(this TBuilder builder, string role)
        where TBuilder : IEndpointConventionBuilder
    {
        return builder.AddEndpointFilter(new RequireRoleFilter(role));
    }
}
