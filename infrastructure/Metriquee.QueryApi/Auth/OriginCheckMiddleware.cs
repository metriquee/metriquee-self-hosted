namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Cross-site request protection on top of the SameSite=Strict cookie: a state-changing <c>/api</c> request
///     (anything but GET, HEAD, OPTIONS) whose <c>Origin</c> header names a different host than the one it was
///     sent to is refused with 403. Browsers send <c>Origin</c> on such requests; clients that send none
///     (scripts, curl) carry no ambient cookie to abuse and pass through.
/// </summary>
public sealed class OriginCheckMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http)
    {
        if (IsUnsafe(http.Request.Method)
            && http.Request.Path.StartsWithSegments("/api")
            && http.Request.Headers.Origin is { Count: > 0 } origin
            && !SameHost(origin.ToString(), http.Request.Host.Host))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            await Results.Problem("Cross-site request refused.", statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden").ExecuteAsync(http);
            return;
        }

        await next(http);
    }

    private static bool IsUnsafe(string method) =>
        !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);

    // Hosts are compared without the port: the dashboard may be reached through a proxy on another port,
    // and a different port on the same host is not a different site for cookies anyway.
    private static bool SameHost(string origin, string host) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase);
}
