using Metriquee.Shared.Apps;

namespace Metriquee.CollectorApi.Auth;

public class ApiKeyAuthFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;

        if (!httpContext.Request.Headers.TryGetValue("X-Api-Key", out var apiKeyHeader)) return Results.Unauthorized();

        var apiKey = apiKeyHeader.ToString();

        // Keys are created from the dashboard (POST /api/apps) and live in the shared app_registry.
        // The collector validates against that registry's in-memory cache — no keys in config.
        var registry = httpContext.RequestServices.GetRequiredService<RegisteredAppStore>();
        if (!registry.IsValidKey(apiKey)) return Results.Unauthorized();

        return await next(context);
    }
}