using System.Text.Json;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Mcp;
using Metriquee.QueryApi.Models;
using Microsoft.AspNetCore.WebUtilities;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     The OAuth 2.1 server AI assistants sign in with (authorization code with PKCE, public clients only).
///     <c>/oauth/authorize</c> sends the browser to the dashboard's consent page, where the usual sign-in (password
///     or SSO) applies; the page asks <c>/api/oauth/consent</c> what to show and posts the answer there. All of it
///     is 404 while MCP is off.
/// </summary>
public static class McpOAuthEndpoints
{
    /// <summary>The dashboard page that asks for consent.</summary>
    public const string ConsentPage = "/connect/authorize";

    private const int MaxStateLength = 2048;
    private const int MaxRegistrationBytes = 32 * 1024;

    public static WebApplication MapMcpOAuthEndpoints(this WebApplication app)
    {
        var open = app.MapGroup("").AddEndpointFilter<McpEnabledFilter>();

        // RFC 9728; clients ask with and without the resource's path at the end.
        open.MapGet(McpUrls.ProtectedResource, ProtectedResource);
        open.MapGet(McpUrls.ProtectedResource + McpUrls.Path, ProtectedResource);
        open.MapGet("/.well-known/oauth-authorization-server", AuthorizationServer);

        open.MapGet("/oauth/authorize", (HttpContext http) => Results.Redirect(ConsentPage + http.Request.QueryString));
        open.MapPost("/oauth/register", RegisterAsync);
        open.MapPost("/oauth/token", TokenAsync).DisableAntiforgery();
        open.MapPost("/oauth/revoke", RevokeAsync).DisableAntiforgery();

        // The browser's own session only: an API token cannot approve a connection.
        var consent = app.MapGroup("/api/oauth/consent").AddEndpointFilter<OperatorAuthFilter>()
            .AddEndpointFilter<SessionOnlyFilter>().AddEndpointFilter<McpEnabledFilter>();
        consent.MapGet("", ShowConsentAsync);
        consent.MapPost("", DecideAsync);
        return app;
    }

    private static IResult ProtectedResource(HttpContext http) => Results.Json(new Dictionary<string, object>
    {
        ["resource"] = McpUrls.Resource(http),
        ["resource_name"] = "Metriquee",
        ["authorization_servers"] = new[] { McpUrls.Base(http) },
        ["scopes_supported"] = new[] { McpUrls.ReadScope, McpUrls.WriteScope },
        ["bearer_methods_supported"] = new[] { "header" }
    });

    private static IResult AuthorizationServer(HttpContext http)
    {
        var issuer = McpUrls.Base(http);
        return Results.Json(new Dictionary<string, object>
        {
            ["issuer"] = issuer,
            ["authorization_endpoint"] = issuer + "/oauth/authorize",
            ["token_endpoint"] = issuer + "/oauth/token",
            ["registration_endpoint"] = issuer + "/oauth/register",
            ["revocation_endpoint"] = issuer + "/oauth/revoke",
            ["scopes_supported"] = new[] { McpUrls.ReadScope, McpUrls.WriteScope },
            ["response_types_supported"] = new[] { "code" },
            ["response_modes_supported"] = new[] { "query" },
            ["grant_types_supported"] = new[] { "authorization_code", "refresh_token" },
            ["token_endpoint_auth_methods_supported"] = new[] { "none" },
            ["revocation_endpoint_auth_methods_supported"] = new[] { "none" },
            ["code_challenge_methods_supported"] = new[] { "S256" },
            ["client_id_metadata_document_supported"] = true,
            ["authorization_response_iss_parameter_supported"] = true
        });
    }

    // ---------------- Registration (RFC 7591) ----------------
    private static async Task<IResult> RegisterAsync(HttpContext http, McpOAuthStore store,
        McpRegistrationThrottle throttle, CancellationToken ct)
    {
        if (!throttle.TryRegister(http))
            return OAuthError("temporarily_unavailable", "Too many registrations; try again in a minute.",
                StatusCodes.Status429TooManyRequests);

        var buffer = new byte[MaxRegistrationBytes + 1];
        var read = await http.Request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        if (read > MaxRegistrationBytes) return OAuthError("invalid_client_metadata", "The request is too large.");

        try
        {
            using var doc = JsonDocument.Parse(buffer.AsMemory(0, read));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return OAuthError("invalid_client_metadata", "A JSON object is required.");
            if (McpClientResolver.RedirectUris(root) is not { } redirectUris)
                return OAuthError("invalid_redirect_uri",
                    "redirect_uris must be https URLs, http URLs on localhost, or an app's own scheme.");

            var client = await store.RegisterAsync(
                McpClientResolver.CleanName(McpClientResolver.Text(root, "client_name"), "Unnamed assistant"),
                redirectUris, ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Json(new Dictionary<string, object>
            {
                ["client_id"] = client.ClientId,
                ["client_id_issued_at"] = new DateTimeOffset(client.CreatedAt).ToUnixTimeSeconds(),
                ["client_name"] = client.Name,
                ["redirect_uris"] = client.RedirectUris,
                ["grant_types"] = new[] { "authorization_code", "refresh_token" },
                ["response_types"] = new[] { "code" },
                ["token_endpoint_auth_method"] = "none"
            }, statusCode: StatusCodes.Status201Created);
        }
        catch (JsonException)
        {
            return OAuthError("invalid_client_metadata", "The request is not valid JSON.");
        }
    }

    // ---------------- Consent ----------------
    private static async Task<IResult> ShowConsentAsync(HttpContext http, McpClientResolver clients,
        CancellationToken ct)
    {
        string? Q(string name) => http.Request.Query[name] is { Count: 1 } value ? value[0] : null;
        var request = new McpConsentRequest(false, true, Q("client_id"), Q("redirect_uri"), Q("response_type"),
            Q("code_challenge"), Q("code_challenge_method"), Q("state"), Q("scope"), Q("resource"));

        var (client, error) = await ClientAsync(request, clients, ct);
        if (client is null) return ApiResults.BadRequest(error!);

        return Results.Ok(new McpConsentView(client.Name, client.MetadataHost,
            McpRedirectUris.Describe(request.RedirectUri!),
            OperatorRoles.Satisfies(http.RequireOperator().Role, OperatorRoles.Admin) && MayWrite(request.Scope),
            RequestError(http, request) is { } invalid ? ErrorRedirect(http, request, invalid.Code, invalid.Detail) : null));
    }

    private static async Task<IResult> DecideAsync(McpConsentRequest? request, HttpContext http,
        McpClientResolver clients, McpOAuthStore store, AuditLog audit, CancellationToken ct)
    {
        if (request is null) return ApiResults.BadRequest("A body is required.");
        var (client, error) = await ClientAsync(request, clients, ct);
        if (client is null) return ApiResults.BadRequest(error!);

        if (RequestError(http, request) is { } invalid)
            return Results.Ok(new McpConsentResult(ErrorRedirect(http, request, invalid.Code, invalid.Detail)));
        if (!request.Approve)
            return Results.Ok(new McpConsentResult(ErrorRedirect(http, request, "access_denied",
                "The connection was declined.")));

        var op = http.RequireOperator();
        var readOnly = request.ReadOnly || !MayWrite(request.Scope)
                                        || !OperatorRoles.Satisfies(op.Role, OperatorRoles.Admin);
        var code = await store.CreateCodeAsync(new McpOAuthCodeDocument
        {
            Email = op.Email,
            ClientId = client.ClientId,
            ClientName = client.Name,
            RedirectUri = request.RedirectUri!,
            Challenge = request.CodeChallenge!,
            Resource = McpUrls.Resource(http),
            ReadOnly = readOnly
        }, ct);
        await audit.WriteAsync(http, AuditActions.McpClientConnected, client.Name, new Dictionary<string, string?>
        {
            ["access"] = readOnly ? "read" : "read and write",
            ["returnsTo"] = McpRedirectUris.Describe(request.RedirectUri!)
        });
        return Results.Ok(new McpConsentResult(Redirect(http, request, new() { ["code"] = code })));
    }

    /// <summary>
    ///     The client, when it may be sent to the redirect URI it gave. Otherwise nothing is ever redirected there:
    ///     the person sees the error here.
    /// </summary>
    private static async Task<(McpClient? Client, string? Error)> ClientAsync(McpConsentRequest request,
        McpClientResolver clients, CancellationToken ct)
    {
        var (client, error) = await clients.FindAsync(request.ClientId, ct);
        if (client is null) return (null, error);
        return request.RedirectUri is { } uri && McpRedirectUris.Matches(client.RedirectUris, uri)
            ? (client, null)
            : (null, "The assistant asked to return to an address it did not register.");
    }

    private static (string Code, string Detail)? RequestError(HttpContext http, McpConsentRequest request)
    {
        if (request.ResponseType != "code") return ("unsupported_response_type", "Only response_type=code is supported.");
        // A SHA-256 hash in base64url is always 43 characters.
        if (request.CodeChallengeMethod != "S256" || request.CodeChallenge is not { Length: 43 } challenge
                                                  || !challenge.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return ("invalid_request", "PKCE with code_challenge_method=S256 is required.");
        if (request.State?.Length > MaxStateLength) return ("invalid_request", "state is too long.");
        if (!string.IsNullOrEmpty(request.Resource) && !McpOAuthStore.SameResource(request.Resource, McpUrls.Resource(http)))
            return ("invalid_target", $"The resource must be {McpUrls.Resource(http)}.");
        return null;
    }

    // Without a scope, or with only ones unknown here, the person decides.
    private static bool MayWrite(string? scope)
    {
        var asked = (scope ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return asked.Contains(McpUrls.WriteScope) || !asked.Contains(McpUrls.ReadScope);
    }

    private static string ErrorRedirect(HttpContext http, McpConsentRequest request, string code, string detail) =>
        Redirect(http, request, new() { ["error"] = code, ["error_description"] = detail });

    private static string Redirect(HttpContext http, McpConsentRequest request, Dictionary<string, string?> parameters)
    {
        if (request.State is { Length: <= MaxStateLength } state) parameters["state"] = state;
        parameters["iss"] = McpUrls.Base(http); // RFC 9207.
        return QueryHelpers.AddQueryString(request.RedirectUri!, parameters);
    }

    // ---------------- Tokens ----------------
    private static async Task<IResult> TokenAsync(HttpContext http, McpOAuthStore store, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await FormAsync(http, ct) is not { } form)
            return OAuthError("invalid_request", "Send application/x-www-form-urlencoded parameters.");

        var clientId = form("client_id");
        if (clientId is null) return OAuthError("invalid_request", "client_id is required.");
        var resource = form("resource");

        McpTokenPair? tokens;
        switch (form("grant_type"))
        {
            case "authorization_code":
                if (form("code") is not { } code || form("code_verifier") is not { } verifier)
                    return OAuthError("invalid_request", "code and code_verifier are required.");
                tokens = (await store.RedeemCodeAsync(code, clientId, form("redirect_uri"), verifier, resource, ct))?.Tokens;
                break;
            case "refresh_token":
                if (form("refresh_token") is not { } refresh)
                    return OAuthError("invalid_request", "refresh_token is required.");
                tokens = await store.RefreshAsync(refresh, clientId, resource, ct);
                break;
            default:
                return OAuthError("unsupported_grant_type", "Use authorization_code or refresh_token.");
        }

        if (tokens is null) return OAuthError("invalid_grant", "It expired, was used or was revoked. Connect again.");
        return Results.Json(new Dictionary<string, object>
        {
            ["access_token"] = tokens.AccessToken,
            ["token_type"] = "Bearer",
            ["expires_in"] = tokens.ExpiresIn,
            ["refresh_token"] = tokens.RefreshToken,
            ["scope"] = tokens.ReadOnly ? McpUrls.ReadScope : $"{McpUrls.ReadScope} {McpUrls.WriteScope}"
        });
    }

    // RFC 7009: the answer is 200 whether or not the token was known.
    private static async Task<IResult> RevokeAsync(HttpContext http, McpOAuthStore store, AuditLog audit,
        CancellationToken ct)
    {
        if (await FormAsync(http, ct) is not { } form || form("token") is not { } token)
            return OAuthError("invalid_request", "token is required.");
        if (await store.RevokeByTokenAsync(token, ct) is { } grant)
            await audit.WriteAsync(http, AuditActions.McpClientRevoked, grant.ClientName,
                new Dictionary<string, string?> { ["by"] = "the assistant" }, grant.Email);
        return Results.Ok();
    }

    /// <summary>Reads a parameter by name: null when missing, empty, repeated or far too long.</summary>
    private static async Task<Func<string, string?>?> FormAsync(HttpContext http, CancellationToken ct)
    {
        if (!http.Request.HasFormContentType) return null;
        try
        {
            var form = await http.Request.ReadFormAsync(ct);
            return name => form[name] is { Count: 1 } v && v[0] is { Length: > 0 and <= 2048 } value ? value : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static IResult OAuthError(string code, string description, int status = StatusCodes.Status400BadRequest) =>
        Results.Json(new Dictionary<string, string> { ["error"] = code, ["error_description"] = description },
            statusCode: status);
}

/// <summary>404 while MCP is off, as if the routes did not exist.</summary>
public sealed class McpEnabledFilter(McpSettingsStore settings) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        (await settings.GetAsync(context.HttpContext.RequestAborted)).Enabled
            ? await next(context)
            : ApiResults.NotFound("MCP is turned off on this instance.");
}
