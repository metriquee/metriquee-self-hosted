using Metriquee.QueryApi.Configuration;
using Microsoft.Extensions.Options;

namespace Metriquee.QueryApi.Apps;

/// <summary>
///     Works out which ingest URL to embed in the connection strings handed to apps.
///     <para>
///         An explicit <c>Ingest__BaseUrl</c> always wins. When it is left empty the URL is the address
///         the operator's browser used for this request plus <c>/ingest</c>: one port serves the dashboard,
///         the Query API and ingest, so a dashboard opened at <c>http://192.168.1.50:8380</c> hands out
///         <c>http://192.168.1.50:8380/ingest</c>.
///     </para>
///     <para>
///         The dashboard's nginx passes the original scheme and host as <c>X-Forwarded-Proto</c> /
///         <c>X-Forwarded-Host</c>. The forwarded-headers middleware applies them to the request only when
///         they come from a trusted proxy, so this reads the request's scheme and host, never raw headers.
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
        if (request is null || string.IsNullOrEmpty(request.Host.Host)) return Fallback;

        // HostString keeps the port and IPv6 brackets as the browser sent them.
        return $"{request.Scheme}://{request.Host.Value}{IngestSettings.PathPrefix}";
    }

    private const string Fallback = "http://localhost:8380" + IngestSettings.PathPrefix;
}
