using Metriquee.Shared.Apps;

namespace Metriquee.IngestApi.Auth;

public class ApiKeyAuthFilter : IEndpointFilter
{
    private const string KeyItem = "Metriquee.IngestKey";

    /// <summary>
    ///     The app and key this request was authenticated with. Only the validated <c>X-Api-Key</c> header
    ///     identifies the app; nothing in the request body does.
    /// </summary>
    public static IngestKeyRef GetKey(HttpContext httpContext)
    {
        return httpContext.Items[KeyItem] as IngestKeyRef?
               ?? throw new InvalidOperationException("Request was not authenticated by ApiKeyAuthFilter.");
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;

        if (!httpContext.Request.Headers.TryGetValue("X-Api-Key", out var apiKeyHeader)) return Results.Unauthorized();

        // Keys are created from the dashboard and stored hashed in the shared app_registry. The ingest
        // API checks the hash against that registry's in-memory snapshot; no keys live in config.
        var registry = httpContext.RequestServices.GetRequiredService<RegisteredAppStore>();
        if (!registry.TryResolveKey(apiKeyHeader.ToString(), out var key)) return Results.Unauthorized();

        httpContext.RequestServices.GetRequiredService<KeyUsageTracker>().Touch(key);
        httpContext.Items[KeyItem] = key;
        return await next(context);
    }
}
