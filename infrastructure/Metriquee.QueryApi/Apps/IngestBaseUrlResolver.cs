using Metriquee.QueryApi.Configuration;
using Microsoft.Extensions.Options;

namespace Metriquee.QueryApi.Apps;

/// <summary>
///     Works out which ingest URL to embed in the connection strings handed to apps.
///     <para>
///         An explicit <c>Ingest__BaseUrl</c> always wins — that is the right answer when the ingest
///         API is behind your own proxy or TLS. When it is left empty the URL is derived from the
///         request the operator's browser just made, so a dashboard opened at
///         <c>http://192.168.1.50:3000</c> hands out <c>http://192.168.1.50:5000</c> instead of a
///         localhost that only resolves on the server.
///     </para>
///     <para>
///         The dashboard proxies <c>/api/</c> through its own nginx, which passes the operator's original
///         scheme and host as <c>X-Forwarded-Proto</c> / <c>X-Forwarded-Host</c>. The forwarded-headers
///         middleware applies them to the request only when they come from a trusted proxy, so this reads
///         the request's scheme and host and never the raw headers.
///     </para>
/// </summary>
public sealed class IngestBaseUrlResolver(IOptions<IngestSettings> options, IHttpContextAccessor accessor)
{
    public string Resolve()
    {
        var settings = options.Value;

        if (!string.IsNullOrWhiteSpace(settings.BaseUrl))
            return settings.BaseUrl.TrimEnd('/');

        var request = accessor.HttpContext?.Request;
        if (request is null) return Fallback(settings.Port);

        var host = request.Host.Host;
        if (string.IsNullOrEmpty(host)) return Fallback(settings.Port);

        // The ingest API is published on its own port, never the one the dashboard was reached on.
        // Rebuilding through HostString re-adds IPv6 brackets where needed.
        return $"{request.Scheme}://{new HostString(host, settings.Port).Value}";
    }

    private static string Fallback(int port) => $"http://localhost:{port}";
}
