using Metriquee.Shared.Apps;

namespace Metriquee.IngestApi.Auth;

public class ApiKeyAuthFilter : IEndpointFilter
{
    private const string ApiKeyItem = "Metriquee.ApiKey";

    /// <summary>
    ///     The ingest key this request was authenticated with. Only the validated <c>X-Api-Key</c> header
    ///     identifies the app; nothing in the request body does.
    /// </summary>
    public static string GetApiKey(HttpContext httpContext)
    {
        return httpContext.Items[ApiKeyItem] as string
               ?? throw new InvalidOperationException("Request was not authenticated by ApiKeyAuthFilter.");
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;

        if (!httpContext.Request.Headers.TryGetValue("X-Api-Key", out var apiKeyHeader)) return Results.Unauthorized();

        var apiKey = apiKeyHeader.ToString();

        // Keys are created from the dashboard (POST /api/apps) and live in the shared app_registry.
        // The ingest API validates against that registry's in-memory cache — no keys in config.
        var registry = httpContext.RequestServices.GetRequiredService<RegisteredAppStore>();
        if (!registry.IsValidKey(apiKey)) return Results.Unauthorized();

        httpContext.Items[ApiKeyItem] = apiKey;
        return await next(context);
    }
}
