using Metriquee.Shared.Apps;

namespace Metriquee.IngestApi.Auth;

/// <summary>
///     First step of every ingest request (<c>/api/logs*</c> and OTLP <c>/v1/traces</c>): checks <c>X-Api-Key</c> before anything reads
///     the body, so a request without a valid key costs a header lookup and gets 401 at once. The order after
///     it is: per-key rate limit (429) → gzip decompression → the 10 MB limit (also on the decompressed
///     body, 413) → JSON parsing.
/// </summary>
public sealed class IngestKeyMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Api-Key";
    private const string KeyItem = "Metriquee.IngestKey";

    /// <summary>
    ///     The app and key this request was authenticated with. Only the validated <c>X-Api-Key</c> header
    ///     identifies the app; nothing in the request body does.
    /// </summary>
    public static IngestKeyRef GetKey(HttpContext http) =>
        TryGetKey(http, out var key)
            ? key
            : throw new InvalidOperationException("Request was not authenticated by IngestKeyMiddleware.");

    public static bool TryGetKey(HttpContext http, out IngestKeyRef key)
    {
        if (http.Items[KeyItem] is IngestKeyRef found)
        {
            key = found;
            return true;
        }

        key = default;
        return false;
    }

    public async Task InvokeAsync(HttpContext http, RegisteredAppStore registry, KeyUsageTracker usage)
    {
        if (!http.Request.Path.StartsWithSegments("/api/logs")
            && !http.Request.Path.StartsWithSegments(Endpoints.OtlpEndpoints.TracesPath))
        {
            await next(http);
            return;
        }

        // Keys are created from the dashboard and stored hashed in the shared app_registry. The ingest API
        // checks the hash against that registry's in-memory snapshot; no keys live in config.
        if (!http.Request.Headers.TryGetValue(HeaderName, out var raw)
            || !registry.TryResolveKey(raw.ToString(), out var key))
        {
            await Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized",
                detail: $"A valid {HeaderName} header is required.").ExecuteAsync(http);
            return;
        }

        // Only gzip is accepted; anything else would reach the JSON parser still compressed.
        var encoding = http.Request.Headers.ContentEncoding.ToString();
        if (encoding.Length > 0 && !encoding.Equals("gzip", StringComparison.OrdinalIgnoreCase))
        {
            await Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType,
                title: "Unsupported Content-Encoding", detail: "Send the body uncompressed or gzip-compressed.")
                .ExecuteAsync(http);
            return;
        }

        usage.Touch(key);
        http.Items[KeyItem] = key;
        await next(http);
    }
}
