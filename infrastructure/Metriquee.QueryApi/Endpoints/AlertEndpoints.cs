using System.Text;
using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Models;
using Metriquee.Shared.Alerting;
using Metriquee.Shared.Security;
using Microsoft.Extensions.Options;
using static Metriquee.QueryApi.Endpoints.EndpointHelpers;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     Operator CRUD for alert channels + rules, and a "send test" action to verify a channel (M4). All
///     routes are mapped onto the already operator-authenticated <c>/api</c> group. Secrets are stored
///     encrypted and returned masked; admins read the full values from <c>/alerts/channels/{id}/secrets</c>.
/// </summary>
internal static class AlertEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        MapChannels(api);
        MapRules(api);
        MapHistory(api);
    }

    // ---------------- Channels ----------------
    private static void MapChannels(RouteGroupBuilder api)
    {
        api.MapGet("/alerts/channels", async Task<IResult> (AlertChannelStore store, CancellationToken ct) =>
            Results.Ok((await store.ListAsync(ct)).Select(MapChannel).ToList()));

        api.MapPost("/alerts/channels", async Task<IResult> (
            CreateChannelRequest? request, HttpContext http,
            AlertChannelStore store, NotificationDispatcher dispatcher, CancellationToken ct) =>
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Name))
                return ApiResults.BadRequest("Field 'name' is required.");

            var type = request.Type?.Trim().ToLowerInvariant() ?? "";
            if (!dispatcher.SupportsType(type))
                return ApiResults.BadRequest(
                    $"Unknown channel type '{type}'. Supported: {string.Join(", ", dispatcher.SupportedTypes)}.");

            var config = BuildConfig(request.Config, new AlertChannelConfig());
            if (ConfigError(type, config) is { } error) return ApiResults.BadRequest(error);

            var doc = new AlertChannelDocument
            {
                Type = type,
                Name = request.Name.Trim(),
                Enabled = request.Enabled ?? true,
                Config = config,
                UpdatedBy = http.RequireOperator().Email
            };

            await store.CreateAsync(doc, ct);
            return Results.Created($"/api/alerts/channels/{doc.Id}", MapChannel(doc));
        }).RequireRole(OperatorRoles.Admin);

        api.MapPut("/alerts/channels/{id}", async Task<IResult> (
            string id, UpdateChannelRequest? request, HttpContext http,
            AlertChannelStore store, CancellationToken ct) =>
        {
            var doc = await store.GetAsync(id, ct);
            if (doc is null) return ApiResults.NotFound($"No alert channel '{id}'.");
            request ??= new UpdateChannelRequest(null, null, null);

            if (request.Name is { } name)
            {
                if (string.IsNullOrWhiteSpace(name)) return ApiResults.BadRequest("Field 'name' cannot be blank.");
                doc.Name = name.Trim();
            }

            if (request.Enabled is { } enabled) doc.Enabled = enabled;
            if (request.Config is not null) doc.Config = BuildConfig(request.Config, doc.Config);
            if (ConfigError(doc.Type, doc.Config) is { } error) return ApiResults.BadRequest(error);

            doc.UpdatedBy = http.RequireOperator().Email;
            await store.ReplaceAsync(doc, ct);
            return Results.Ok(MapChannel(doc));
        }).RequireRole(OperatorRoles.Admin);

        api.MapDelete("/alerts/channels/{id}", async Task<IResult> (
            string id, AlertChannelStore store, CancellationToken ct) =>
            await store.DeleteAsync(id, ct)
                ? Results.NoContent()
                : ApiResults.NotFound($"No alert channel '{id}'.")).RequireRole(OperatorRoles.Admin);

        // The full secret values behind the masked ones ("Show" in the dashboard). Admins only.
        api.MapGet("/alerts/channels/{id}/secrets", async Task<IResult> (
            string id, HttpContext http, AlertChannelStore store, AuditLog audit, CancellationToken ct) =>
        {
            var channel = await store.GetAsync(id, ct);
            if (channel is not null)
                await audit.WriteAsync(http, AuditActions.ChannelSecretsViewed, id,
                    new Dictionary<string, string?> { ["channel"] = channel.Name, ["type"] = channel.Type });
            return channel is null
                ? ApiResults.NotFound($"No alert channel '{id}'.")
                : Results.Ok(new ChannelSecretsView(channel.Config.BotToken, channel.Config.Secret,
                    channel.Config.Headers));
        }).RequireRole(OperatorRoles.Admin);

        // Send a one-off test message so the operator can verify a bot token / webhook before relying on it.
        // Works even for a disabled channel (you're verifying config).
        api.MapPost("/alerts/channels/{id}/test", async Task<IResult> (
            string id, AlertChannelStore store, NotificationDispatcher dispatcher, CancellationToken ct) =>
        {
            var channel = await store.GetAsync(id, ct);
            if (channel is null) return ApiResults.NotFound($"No alert channel '{id}'.");

            var notification = new AlertNotification(
                RuleName: "Test notification",
                Severity: AlertSeverity.Info,
                Summary: $"Test alert from Metriquee for “{channel.Name}”",
                Condition: "manual test",
                Observed: "If you can read this, the channel is configured correctly.",
                Timestamp: DateTimeOffset.UtcNow);

            var result = await dispatcher.SendAsync(channel, notification, ct);
            return Results.Ok(new TestChannelResult(result.Success, result.Error));
        }).RequireRole(OperatorRoles.Admin);
    }

    // ---------------- Rules ----------------
    private static void MapRules(RouteGroupBuilder api)
    {
        // All rules (global view).
        api.MapGet("/alerts/rules", async Task<IResult> (AlertRuleStore store, CancellationToken ct) =>
            Results.Ok((await store.ListAsync(ct)).Select(MapRule).ToList()));

        // Rules for one app, including global ("*") rules.
        api.MapGet("/apps/{appId}/alerts/rules", async Task<IResult> (
            string appId, AppRegistry registry, AlertRuleStore store, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            return Results.Ok((await store.ListForAppAsync(resolved.AppId, ct)).Select(MapRule).ToList());
        });

        // Create a global rule (AppId defaults to "*"; an explicit AppId must resolve).
        api.MapPost("/alerts/rules", async Task<IResult> (
            CreateRuleRequest? request, HttpContext http, AppRegistry registry,
            AlertRuleStore rules, AlertChannelStore channels, CancellationToken ct) =>
        {
            var appId = string.IsNullOrWhiteSpace(request?.AppId) ? AlertRuleDocument.GlobalAppId : request!.AppId!;
            if (appId != AlertRuleDocument.GlobalAppId && !TryApp(registry, appId, out _, out var appError))
                return appError;
            return await CreateRule(request, appId, http, rules, channels, ct);
        }).RequireRole(OperatorRoles.Admin);

        // Create a rule scoped to a specific app.
        api.MapPost("/apps/{appId}/alerts/rules", async Task<IResult> (
            string appId, CreateRuleRequest? request, HttpContext http, AppRegistry registry,
            AlertRuleStore rules, AlertChannelStore channels, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            return await CreateRule(request, resolved.AppId, http, rules, channels, ct);
        }).RequireRole(OperatorRoles.Admin);

        api.MapPut("/alerts/rules/{id}", async Task<IResult> (
            string id, UpdateRuleRequest? request, HttpContext http,
            AlertRuleStore rules, AlertChannelStore channels, CancellationToken ct) =>
        {
            var doc = await rules.GetAsync(id, ct);
            if (doc is null) return ApiResults.NotFound($"No alert rule '{id}'.");
            request ??= new UpdateRuleRequest(null, null, null, null, null, null, null, null, null);

            if (request.Name is { } name)
            {
                if (string.IsNullOrWhiteSpace(name)) return ApiResults.BadRequest("Field 'name' cannot be blank.");
                doc.Name = name.Trim();
            }

            if (request.Enabled is { } enabled) doc.Enabled = enabled;
            if (request.ConditionType is { } condition) doc.ConditionType = condition.Trim().ToLowerInvariant();
            if (request.Threshold is { } threshold) doc.Threshold = threshold;
            if (request.WindowSeconds is { } window) doc.WindowSeconds = window;
            if (request.EnvironmentFilter is { } env) doc.EnvironmentFilter = string.IsNullOrWhiteSpace(env) ? null : env.Trim();
            if (request.Severity is { } severity) doc.Severity = severity.Trim().ToLowerInvariant();
            if (request.ChannelIds is { } channelIds) doc.ChannelIds = channelIds;
            if (request.CooldownSeconds is { } cooldown) doc.CooldownSeconds = Math.Max(0, cooldown);

            if (await RuleError(doc, channels, ct) is { } error) return ApiResults.BadRequest(error);

            doc.UpdatedBy = http.RequireOperator().Email;
            await rules.ReplaceAsync(doc, ct);
            return Results.Ok(MapRule(doc));
        }).RequireRole(OperatorRoles.Admin);

        api.MapDelete("/alerts/rules/{id}", async Task<IResult> (
            string id, AlertRuleStore rules, CancellationToken ct) =>
            await rules.DeleteAsync(id, ct)
                ? Results.NoContent()
                : ApiResults.NotFound($"No alert rule '{id}'.")).RequireRole(OperatorRoles.Admin);
    }

    // ---------------- History ----------------
    private static void MapHistory(RouteGroupBuilder api)
    {
        // Fired/recovered alerts for an app, most-recent-first, with the same range + cursor convention as the
        // other list endpoints. History is always app-scoped (a global rule fires once per concrete app).
        api.MapGet("/apps/{appId}/alerts/history", async Task<IResult> (
            string appId, string? from, string? to, string? cursor, int? limit,
            AppRegistry registry, AlertHistoryStore store, IOptions<QueryLimitsSettings> limits,
            CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            return Results.Ok(await HistoryPageAsync(store, resolved.AppId, range, cursor,
                ResolveLimit(limit, limits.Value), ct));
        }).RequireRole(OperatorRoles.Admin);
    }

    internal static async Task<Paged<AlertHistoryView>> HistoryPageAsync(AlertHistoryStore store, string appId,
        TimeRange range, string? cursor, int take, CancellationToken ct)
    {
        DateTime? beforeFiredAt = null;
        string? beforeId = null;
        if (TryDecodeHistoryCursor(cursor, out var cf, out var cid))
        {
            beforeFiredAt = cf;
            beforeId = cid;
        }

        var rows = (await store.ListForAppAsync(appId, range.From.UtcDateTime, range.To.UtcDateTime,
            beforeFiredAt, beforeId, take + 1, ct)).ToList();

        string? next = null;
        if (rows.Count > take)
        {
            rows = rows.Take(take).ToList();
            var last = rows[^1];
            next = EncodeHistoryCursor(last.FiredAt, last.Id);
        }

        return new Paged<AlertHistoryView>(rows.Select(MapHistory).ToList(), next);
    }

    private static async Task<IResult> CreateRule(
        CreateRuleRequest? request, string appId, HttpContext http,
        AlertRuleStore rules, AlertChannelStore channels, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Name))
            return ApiResults.BadRequest("Field 'name' is required.");

        var doc = new AlertRuleDocument
        {
            AppId = appId,
            Name = request.Name.Trim(),
            Enabled = request.Enabled ?? true,
            ConditionType = request.ConditionType?.Trim().ToLowerInvariant() ?? "",
            Threshold = request.Threshold,
            WindowSeconds = request.WindowSeconds,
            EnvironmentFilter = string.IsNullOrWhiteSpace(request.EnvironmentFilter) ? null : request.EnvironmentFilter.Trim(),
            Severity = string.IsNullOrWhiteSpace(request.Severity) ? AlertSeverities.Warning : request.Severity.Trim().ToLowerInvariant(),
            ChannelIds = request.ChannelIds ?? [],
            CooldownSeconds = Math.Max(0, request.CooldownSeconds ?? 300)
        };

        if (await RuleError(doc, channels, ct) is { } error) return ApiResults.BadRequest(error);

        doc.UpdatedBy = http.RequireOperator().Email;
        await rules.CreateAsync(doc, ct);
        return Results.Created($"/api/alerts/rules/{doc.Id}", MapRule(doc));
    }

    // ---------------- Validation + mapping ----------------
    private static string? ConfigError(string type, AlertChannelConfig config) => type switch
    {
        "telegram" when string.IsNullOrWhiteSpace(config.BotToken) => "Telegram channel requires 'config.botToken'.",
        "telegram" when string.IsNullOrWhiteSpace(config.ChatId) => "Telegram channel requires 'config.chatId'.",
        "webhook" when string.IsNullOrWhiteSpace(config.Url) => "Webhook channel requires 'config.url'.",
        "webhook" when !IsHttpUrl(config.Url!) => "Webhook 'config.url' must be an absolute http(s) URL.",
        _ when config.Headers is { Count: > InputLimits.MaxHeaders } =>
            $"At most {InputLimits.MaxHeaders} webhook headers are allowed.",
        _ when config.Headers?.Any(h => h.Key.Length is 0 or > InputLimits.HeaderName
                                        || h.Value.Length > InputLimits.Secret) == true =>
            $"Webhook header names must be 1-{InputLimits.HeaderName} characters and values at most {InputLimits.Secret}.",
        _ => null
    };

    private static async Task<string?> RuleError(AlertRuleDocument doc, AlertChannelStore channels, CancellationToken ct)
    {
        if (!AlertConditions.IsValid(doc.ConditionType))
            return $"Unknown conditionType '{doc.ConditionType}'.";
        if (!AlertSeverities.IsValid(doc.Severity))
            return "Severity must be one of: info, warning, critical.";
        if (AlertConditions.NeedsThreshold(doc.ConditionType) && doc.Threshold is null)
            return $"Condition '{doc.ConditionType}' requires a numeric 'threshold'.";

        if (doc.ConditionType == AlertConditions.Platform)
        {
            // About Metriquee itself, not an app.
            doc.AppId = AlertRuleDocument.GlobalAppId;
            doc.EnvironmentFilter = null;
        }

        if (AlertConditions.IsThreshold(doc.ConditionType) && (doc.WindowSeconds is null || doc.WindowSeconds <= 0))
            doc.WindowSeconds = 300; // sensible default window for window-based conditions

        if (doc.ChannelIds.Count > 0)
        {
            var found = await channels.GetManyAsync(doc.ChannelIds, ct);
            if (found.Count != doc.ChannelIds.Distinct().Count())
                return "One or more channelIds do not exist.";
        }

        return null;
    }

    // Merge an incoming config patch over the existing one. Secret fields: null = keep, "" = clear,
    // value = set. Non-secret fields: null = keep, value = set (send {} to clear headers). A value equal to
    // the masked form of the current one (the dashboard sends back what it showed) keeps the current value.
    private static AlertChannelConfig BuildConfig(ChannelConfigRequest? patch, AlertChannelConfig current)
    {
        if (patch is null) return current;
        return new AlertChannelConfig
        {
            BotToken = MergeSecret(patch.BotToken, current.BotToken),
            Secret = MergeSecret(patch.Secret, current.Secret),
            ChatId = patch.ChatId ?? current.ChatId,
            Url = patch.Url ?? current.Url,
            Headers = patch.Headers?.ToDictionary(h => h.Key,
                h => current.Headers?.TryGetValue(h.Key, out var old) == true && h.Value == SecretProtector.Mask(old)
                    ? old
                    : h.Value) ?? current.Headers
        };
    }

    private static string? MergeSecret(string? incoming, string? existing) =>
        incoming is null || incoming == SecretProtector.Mask(existing) ? existing
        : incoming.Length == 0 ? null
        : incoming;

    private static bool IsHttpUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static ChannelView MapChannel(AlertChannelDocument c) => new(
        c.Id, c.Type, c.Name, c.Enabled,
        new ChannelConfigView(
            c.Config.ChatId, c.Config.Url,
            c.Config.Headers?.ToDictionary(h => h.Key, h => SecretProtector.Mask(h.Value) ?? string.Empty),
            BotToken: SecretProtector.Mask(c.Config.BotToken),
            Secret: SecretProtector.Mask(c.Config.Secret)),
        c.CreatedAt, c.UpdatedAt, c.UpdatedBy);

    private static RuleView MapRule(AlertRuleDocument r) => new(
        r.Id, r.AppId, r.Name, r.Enabled, r.ConditionType, r.Threshold, r.WindowSeconds,
        r.EnvironmentFilter, r.Severity, r.ChannelIds, r.CooldownSeconds, r.CreatedAt, r.UpdatedAt, r.UpdatedBy);

    private static AlertHistoryView MapHistory(AlertHistoryDocument h) => new(
        h.Id, h.RuleId, h.RuleName, h.ConditionType, h.Severity, h.Summary, h.Observed, h.Environment,
        h.IsRecovery,
        new DateTimeOffset(DateTime.SpecifyKind(h.FiredAt, DateTimeKind.Utc), TimeSpan.Zero),
        h.Deliveries.Select(d => new AlertDeliveryView(d.ChannelId, d.ChannelName, d.Type, d.Success, d.Error))
            .ToList());

    // Opaque keyset cursor over (FiredAt desc, Id desc) for the history list — mirrors Cursor's base64url form.
    private static string EncodeHistoryCursor(DateTime firedAt, string id) =>
        Base64Url.Encode(Encoding.UTF8.GetBytes($"{firedAt.Ticks}:{id}"));

    private static bool TryDecodeHistoryCursor(string? cursor, out DateTime firedAt, out string id)
    {
        firedAt = default;
        id = string.Empty;
        if (string.IsNullOrEmpty(cursor)) return false;

        try
        {
            var raw = Encoding.UTF8.GetString(Base64Url.Decode(cursor));
            var sep = raw.IndexOf(':');
            if (sep <= 0 || !long.TryParse(raw[..sep], out var ticks)) return false;

            firedAt = new DateTime(ticks, DateTimeKind.Utc);
            id = raw[(sep + 1)..];
            return id.Length > 0;
        }
        catch
        {
            return false;
        }
    }
}
