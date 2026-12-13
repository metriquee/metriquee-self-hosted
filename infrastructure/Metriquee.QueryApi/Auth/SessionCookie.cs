namespace Metriquee.QueryApi.Auth;

/// <summary>
///     The login session travels only in an httpOnly, SameSite=Strict cookie scoped to <c>/api</c>, so page
///     scripts never see it. It is marked Secure when the request came over HTTPS (directly, or through a
///     trusted proxy's <c>X-Forwarded-Proto</c>); over plain HTTP a Secure cookie would never be sent back.
/// </summary>
public static class SessionCookie
{
    public const string Name = "mq_session";

    public static string? Read(HttpRequest request) =>
        request.Cookies.TryGetValue(Name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>Sets the cookie. The browser keeps it at most <paramref name="keepFor" />; the server ends idle sessions sooner.</summary>
    public static void Write(HttpContext http, string token, TimeSpan keepFor)
    {
        http.Response.Cookies.Append(Name, token, Options(http, DateTimeOffset.UtcNow + keepFor));
    }

    public static void Clear(HttpContext http)
    {
        http.Response.Cookies.Delete(Name, Options(http, null));
    }

    private static CookieOptions Options(HttpContext http, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = http.Request.IsHttps,
        Path = "/api",
        Expires = expires,
        IsEssential = true
    };
}
