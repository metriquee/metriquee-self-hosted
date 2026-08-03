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
///         The dashboard proxies <c>/api/</c> through its own nginx, so the operator's original
///         scheme and host arrive as <c>X-Forwarded-Proto</c> / <c>X-Forwarded-Host</c>; a direct call
///         to the published Query API port falls back to the request's own scheme and host.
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

        var scheme = FirstHeaderValue(request, "X-Forwarded-Proto") ?? request.Scheme;

        // X-Forwarded-Host may carry a port; HostString parses it off and unwraps IPv6 brackets.
        var forwarded = FirstHeaderValue(request, "X-Forwarded-Host");
        var host = forwarded is not null ? new HostString(forwarded).Host : request.Host.Host;
        if (string.IsNullOrEmpty(host)) return Fallback(settings.Port);

        // The ingest API is published on its own port, never the one the dashboard was reached on.
        // Rebuilding through HostString re-adds IPv6 brackets where needed.
        return $"{scheme}://{new HostString(host, settings.Port).Value}";
    }

    private static string Fallback(int port) => $"http://localhost:{port}";

    private static string? FirstHeaderValue(HttpRequest request, string name)
    {
        var raw = request.Headers[name].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(raw)) return null;

        // Chained proxies append to these; the client-facing value is the first one.
        var first = raw.Split(',')[0].Trim();
        return first.Length == 0 ? null : first;
    }
}
