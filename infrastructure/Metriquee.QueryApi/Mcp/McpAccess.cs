using System.Net;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Microsoft.AspNetCore.Http.Features;

namespace Metriquee.QueryApi.Mcp;

/// <summary>The public addresses of the MCP endpoint and the OAuth server, from the request that is served.</summary>
public static class McpUrls
{
    public const string Path = "/mcp";
    public const string ReadScope = "metriquee:read";
    public const string WriteScope = "metriquee:write";
    public const string ProtectedResource = "/.well-known/oauth-protected-resource";

    /// <summary>Scheme and host as the client sees them (forwarded headers count only from trusted proxies).</summary>
    public static string Base(HttpContext http) =>
        $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}";

    public static string Resource(HttpContext http) => Base(http) + Path;
}

/// <summary>
///     Guards <c>/mcp</c>: 404 while MCP is off, then a personal API token or an OAuth access token in
///     <c>Authorization: Bearer</c>. Never the session cookie, so a web page cannot use a signed-in browser here.
///     A 401 tells the client where to sign in (RFC 9728).
/// </summary>
public sealed class McpAccessMiddleware(RequestDelegate next)
{
    private const long MaxBodyBytes = 1024 * 1024;

    private static readonly string[] AssistantHosts = ["claude.ai", "claude.com", "chatgpt.com", "chat.openai.com"];

    public async Task InvokeAsync(HttpContext http)
    {
        if (!http.Request.Path.StartsWithSegments(McpUrls.Path))
        {
            await next(http);
            return;
        }

        var ct = http.RequestAborted;
        var settings = await http.RequestServices.GetRequiredService<McpSettingsStore>().GetAsync(ct);
        if (!settings.Enabled)
        {
            await ApiResults.NotFound("MCP is turned off on this instance.").ExecuteAsync(http);
            return;
        }

        if (!OriginAllowed(http.Request))
        {
            await ApiResults.Forbidden("Requests from this website are refused.").ExecuteAsync(http);
            return;
        }

        if (await AuthenticateAsync(http, settings, ct) is not { } caller)
        {
            http.Response.Headers.WWWAuthenticate =
                $"Bearer resource_metadata=\"{McpUrls.Base(http)}{McpUrls.ProtectedResource}{McpUrls.Path}\", "
                + $"scope=\"{McpUrls.ReadScope} {McpUrls.WriteScope}\"";
            await Results.Problem("Sign in with OAuth or send a Metriquee API token.",
                statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized").ExecuteAsync(http);
            return;
        }

        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = MaxBodyBytes;
        http.Items[OperatorContext.ItemsKey] = caller.Operator;
        http.Items[McpCaller.ItemsKey] = caller;
        await next(http);
    }

    private static async Task<McpCaller?> AuthenticateAsync(HttpContext http, McpSettings settings, CancellationToken ct)
    {
        if (OperatorAuthFilter.BearerToken(http.Request) is not { } bearer) return null;
        var users = http.RequestServices.GetRequiredService<OperatorUserStore>();

        if (ApiTokenStore.LooksLikeToken(bearer))
        {
            var token = await http.RequestServices.GetRequiredService<ApiTokenStore>().ResolveAsync(bearer, ct, mcp: true);
            if (token is null || await users.FindAsync(token.Email, ct) is not { Disabled: false } owner) return null;
            return new McpCaller(new OperatorContext(owner.Email,
                token.ReadOnly ? OperatorRoles.Viewer : owner.Role, "token:" + token.Id, token.Name), settings, token.Name);
        }

        var grant = await http.RequestServices.GetRequiredService<McpOAuthStore>().ResolveAsync(bearer, ct);
        if (grant is null || !McpOAuthStore.SameResource(grant.Resource, McpUrls.Resource(http))) return null;
        if (await users.FindAsync(grant.Email, ct) is not { Disabled: false } user) return null;
        return new McpCaller(new OperatorContext(user.Email, grant.ReadOnly ? OperatorRoles.Viewer : user.Role,
            "mcp:" + grant.Id, Via: $"AI assistant \"{grant.ClientName}\""), settings, grant.ClientName);
    }

    // The MCP specification asks servers to check Origin (DNS rebinding). Clients that are not browsers send none.
    private static bool OriginAllowed(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return true; // An editor's own scheme.
        return string.Equals(uri.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase)
               || (uri.Scheme == Uri.UriSchemeHttps && AssistantHosts.Contains(uri.Host))
               || uri.Host == "localhost"
               || (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
    }
}
