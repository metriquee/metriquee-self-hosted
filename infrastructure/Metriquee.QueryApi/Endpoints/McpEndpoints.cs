using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Mcp;
using Metriquee.QueryApi.Models;
using Microsoft.Extensions.Options;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     MCP in the dashboard: the connect page (anyone signed in, with their own connections) and the settings
///     (superadmins: on/off, tools, apps, limits and everyone's connections).
/// </summary>
public static class McpEndpoints
{
    private const string OAuthKind = "oauth";
    private const string TokenKind = "token";
    private const int MinRows = 10;

    public static WebApplication MapMcpEndpoints(this WebApplication app)
    {
        var own = app.MapGroup("/api/mcp").AddEndpointFilter<OperatorAuthFilter>();

        own.MapGet("", async (HttpContext http, McpSettingsStore store, CancellationToken ct) =>
            Results.Ok(new McpInfoResponse((await store.GetAsync(ct)).Enabled, McpUrls.Resource(http))));

        own.MapGet("/connections", async (HttpContext http, McpOAuthStore grants, ApiTokenStore tokens,
                CancellationToken ct) => Results.Ok(await ListAsync(grants, tokens, http.RequireOperator().Email, ct)))
            .AddEndpointFilter<SessionOnlyFilter>();

        // Only OAuth connections: the person's API tokens are managed on the account page.
        own.MapDelete("/connections/{id}", async Task<IResult> (string id, HttpContext http, McpOAuthStore grants,
            AuditLog audit, CancellationToken ct) =>
        {
            if (await grants.RevokeAsync(id, http.RequireOperator().Email, ct) is not { } grant)
                return ApiResults.NotFound("No such connection.");
            await audit.WriteAsync(http, AuditActions.McpClientRevoked, grant.ClientName);
            return Results.NoContent();
        }).AddEndpointFilter<SessionOnlyFilter>();

        var settings = app.MapGroup("/api/settings/mcp").AddEndpointFilter<OperatorAuthFilter>()
            .RequireRole(OperatorRoles.SuperAdmin);

        settings.MapGet("", async (HttpContext http, McpSettingsStore store, CancellationToken ct) =>
            Results.Ok(View(http, await store.GetAsync(ct))));

        settings.MapPut("", async Task<IResult> (McpSettingsRequest? request, HttpContext http, McpSettingsStore store,
            AppRegistry apps, IOptions<QueryLimitsSettings> limits, AuditLog audit, CancellationToken ct) =>
        {
            if (request is null) return ApiResults.BadRequest("A body is required.");
            if (request.CallsPerMinute is < 1 or > McpSettings.MaxCallsPerMinute)
                return ApiResults.BadRequest($"Calls per minute must be between 1 and {McpSettings.MaxCallsPerMinute}.");
            if (request.MaxRows < MinRows || request.MaxRows > limits.Value.MaxPageSize)
                return ApiResults.BadRequest($"Rows per answer must be between {MinRows} and {limits.Value.MaxPageSize}.");
            var disabled = (request.DisabledTools ?? []).Distinct().ToList();
            if (disabled.FirstOrDefault(t => McpToolCatalog.Find(t) is null) is { } unknown)
                return ApiResults.BadRequest($"There is no tool '{unknown}'.");
            // An app deleted in the meantime just drops out.
            var known = apps.All.Select(a => a.AppId).ToHashSet();
            var appIds = (request.AppIds ?? []).Distinct().Where(known.Contains).ToList();

            var before = await store.GetAsync(ct);
            var saved = new McpSettings
            {
                Enabled = request.Enabled,
                DisabledTools = disabled,
                AllApps = request.AllApps,
                AppIds = request.AllApps ? [] : appIds,
                CallsPerMinute = request.CallsPerMinute,
                MaxRows = request.MaxRows,
                UpdatedAt = DateTime.UtcNow,
                UpdatedBy = http.RequireOperator().Email
            };
            await store.SaveAsync(saved, ct);
            await audit.WriteAsync(http, AuditActions.McpSettingsChanged, null, new Dictionary<string, string?>
            {
                ["enabled"] = before.Enabled == saved.Enabled ? OnOff(saved.Enabled)
                    : $"{OnOff(before.Enabled)} → {OnOff(saved.Enabled)}",
                ["toolsOff"] = disabled.Count == 0 ? "none" : string.Join(", ", disabled),
                ["apps"] = saved.AllApps ? "all" : string.Join(", ", appIds),
                ["callsPerMinute"] = saved.CallsPerMinute.ToString(),
                ["maxRows"] = saved.MaxRows.ToString()
            });
            return Results.Ok(View(http, saved));
        });

        settings.MapGet("/connections", async (McpOAuthStore grants, ApiTokenStore tokens, CancellationToken ct) =>
            Results.Ok(await ListAsync(grants, tokens, null, ct)));

        settings.MapDelete("/connections/{kind}/{id}", async Task<IResult> (string kind, string id, HttpContext http,
            McpOAuthStore grants, ApiTokenStore tokens, AuditLog audit, CancellationToken ct) =>
        {
            string name, owner;
            if (kind == OAuthKind && await grants.RevokeAsync(id, null, ct) is { } grant)
                (name, owner) = (grant.ClientName, grant.Email);
            else if (kind == TokenKind && await tokens.RevokeUsedWithMcpAsync(id, ct) is { } token)
                (name, owner) = (token.Name, token.Email);
            else return ApiResults.NotFound("No such connection.");

            await audit.WriteAsync(http, AuditActions.McpClientRevoked, name,
                new Dictionary<string, string?> { ["kind"] = kind, ["owner"] = owner });
            return Results.NoContent();
        });
        return app;
    }

    private static string OnOff(bool on) => on ? "on" : "off";

    private static McpSettingsResponse View(HttpContext http, McpSettings s) => new(
        s.Enabled, McpUrls.Resource(http),
        McpToolCatalog.All.Select(t => new McpToolView(t.Name, t.Title, t.Write, t.RequiredRole,
            !s.DisabledTools.Contains(t.Name))).ToList(),
        s.AllApps, s.AppIds, s.CallsPerMinute, s.MaxRows, s.UpdatedAt, s.UpdatedBy);

    private static async Task<List<McpConnectionView>> ListAsync(McpOAuthStore grants, ApiTokenStore tokens,
        string? email, CancellationToken ct)
    {
        var list = (await grants.ListAsync(email, ct)).Select(g => new McpConnectionView(OAuthKind, g.Id, g.Email,
            g.ClientName, g.RedirectHost, g.ReadOnly, g.CreatedAt, g.LastUsedAt, g.ExpiresAt));
        var used = (await tokens.ListUsedWithMcpAsync(email, ct)).Select(t => new McpConnectionView(TokenKind, t.Id,
            t.Email, t.Name, null, t.ReadOnly, t.CreatedAt, t.McpLastUsedAt, t.ExpiresAt));
        return list.Concat(used).OrderByDescending(c => c.CreatedAt).ToList();
    }
}
