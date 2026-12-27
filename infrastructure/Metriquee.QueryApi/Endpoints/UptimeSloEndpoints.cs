using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Slo;
using Metriquee.Shared.Uptime;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     An app's uptime checks (URLs the worker requests every 1–5 minutes) and its SLOs (objectives over its own
///     requests). Everyone reads; admins change them.
/// </summary>
public static class UptimeSloEndpoints
{
    public const int MaxChecksPerApp = 50;
    public const int MaxSlosPerApp = 50;

    public static WebApplication MapUptimeSloEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/apps/{appId}").AddEndpointFilter<OperatorAuthFilter>();

        // ---- Uptime ----
        api.MapGet("/uptime", async Task<IResult> (string appId, RegisteredAppStore apps, UptimeStore store,
            CancellationToken ct) =>
        {
            if (apps.ByAppId(appId) is null) return NoApp(appId);
            return Results.Ok(await UptimeViewsAsync(store, appId, ct));
        });

        api.MapPost("/uptime", async Task<IResult> (string appId, UptimeCheckRequest? request, HttpContext http,
            RegisteredAppStore apps, UptimeStore store, CancellationToken ct) =>
        {
            if (apps.ByAppId(appId) is null) return NoApp(appId);
            if (CheckError(request) is { } error) return ApiResults.BadRequest(error);
            if ((await store.ListAsync(appId, ct)).Count >= MaxChecksPerApp)
                return ApiResults.Conflict($"An app can have at most {MaxChecksPerApp} uptime checks.");

            var now = DateTime.UtcNow;
            var check = new UptimeCheckDocument
            {
                Id = Guid.NewGuid().ToString("N"), AppId = appId, CreatedAt = now, NextRunAt = now
            };
            Apply(check, request!, http);
            await store.CreateAsync(check, ct);
            return Results.Ok(UptimeCheckView.From(check, null, null, null));
        }).RequireRole(OperatorRoles.Admin);

        api.MapPut("/uptime/{id}", async Task<IResult> (string appId, string id, UptimeCheckRequest? request,
            HttpContext http, UptimeStore store, CancellationToken ct) =>
        {
            if (CheckError(request) is { } error) return ApiResults.BadRequest(error);
            var check = await store.GetAsync(appId, id, ct);
            if (check is null) return ApiResults.NotFound("No such uptime check.");
            Apply(check, request!, http);
            await store.UpdateSettingsAsync(check, ct);
            return Results.Ok(UptimeCheckView.From(check, null, null, null));
        }).RequireRole(OperatorRoles.Admin);

        api.MapDelete("/uptime/{id}", async Task<IResult> (string appId, string id, UptimeStore store,
            CancellationToken ct) =>
            await store.DeleteAsync(appId, id, ct) ? Results.NoContent() : ApiResults.NotFound("No such uptime check."))
            .RequireRole(OperatorRoles.Admin);

        // One check's runs (newest first, at most 1440) and outages (newest first, at most 100).
        api.MapGet("/uptime/{id}/history", async Task<IResult> (string appId, string id, int? hours,
            UptimeStore store, CancellationToken ct) =>
        {
            var check = await store.GetAsync(appId, id, ct);
            if (check is null) return ApiResults.NotFound("No such uptime check.");
            var from = DateTime.UtcNow.AddHours(-Math.Clamp(hours ?? 24, 1, 24 * 30));
            var results = await store.ResultCollection.Find(r => r.CheckId == id && r.At >= from)
                .SortByDescending(r => r.At).Limit(1440).ToListAsync(ct);
            var outages = await store.OutageCollection.Find(o => o.CheckId == id)
                .SortByDescending(o => o.StartedAt).Limit(100).ToListAsync(ct);
            return Results.Ok(new UptimeHistoryResponse(
                results.Select(r => new UptimeRunView(r.At, r.Up, r.StatusCode, r.LatencyMs, r.Error)).ToList(),
                outages.Select(o => new UptimeOutageView(o.StartedAt, o.EndedAt, o.Reason)).ToList()));
        });

        // ---- SLOs ----
        api.MapGet("/slos", async Task<IResult> (string appId, RegisteredAppStore apps, SloStore store,
            CancellationToken ct) =>
        {
            if (apps.ByAppId(appId) is null) return NoApp(appId);
            var views = new List<SloView>();
            foreach (var slo in await store.ListAsync(appId, ct)) views.Add(await StatusAsync(store, slo, false, ct));
            return Results.Ok(views);
        });

        api.MapGet("/slos/{id}", async Task<IResult> (string appId, string id, SloStore store, CancellationToken ct) =>
            await store.GetAsync(appId, id, ct) is { } slo
                ? Results.Ok(await StatusAsync(store, slo, true, ct))
                : ApiResults.NotFound("No such SLO."));

        api.MapPost("/slos", async Task<IResult> (string appId, SloRequest? request, HttpContext http,
            RegisteredAppStore apps, SloStore store, CancellationToken ct) =>
        {
            if (apps.ByAppId(appId) is null) return NoApp(appId);
            if (SloError(request) is { } error) return ApiResults.BadRequest(error);
            if ((await store.ListAsync(appId, ct)).Count >= MaxSlosPerApp)
                return ApiResults.Conflict($"An app can have at most {MaxSlosPerApp} SLOs.");
            var now = DateTime.UtcNow;
            var slo = new SloDocument { Id = Guid.NewGuid().ToString("N"), AppId = appId, CreatedAt = now };
            Apply(slo, request!, http);
            await store.CreateAsync(slo, ct);
            return Results.Ok(await StatusAsync(store, slo, false, ct));
        }).RequireRole(OperatorRoles.Admin);

        api.MapPut("/slos/{id}", async Task<IResult> (string appId, string id, SloRequest? request, HttpContext http,
            SloStore store, CancellationToken ct) =>
        {
            if (SloError(request) is { } error) return ApiResults.BadRequest(error);
            var slo = await store.GetAsync(appId, id, ct);
            if (slo is null) return ApiResults.NotFound("No such SLO.");
            Apply(slo, request!, http);
            await store.ReplaceAsync(slo, ct);
            return Results.Ok(await StatusAsync(store, slo, false, ct));
        }).RequireRole(OperatorRoles.Admin);

        api.MapDelete("/slos/{id}", async Task<IResult> (string appId, string id, SloStore store, CancellationToken ct) =>
            await store.DeleteAsync(appId, id, ct) ? Results.NoContent() : ApiResults.NotFound("No such SLO."))
            .RequireRole(OperatorRoles.Admin);

        return app;
    }

    private static IResult NoApp(string appId) => ApiResults.NotFound($"No registered app '{appId}'.");

    private static string? CheckError(UptimeCheckRequest? r)
    {
        if (r is null) return "A body is required.";
        if (string.IsNullOrWhiteSpace(r.Name)) return "Field 'name' is required.";
        if (!Uri.TryCreate(r.Url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return "Field 'url' must be an absolute http(s) URL.";
        if (r.Method is not (null or "GET" or "HEAD")) return "Field 'method' must be GET or HEAD.";
        if (r.IntervalSeconds is < UptimeCheckDocument.MinIntervalSeconds or > UptimeCheckDocument.MaxIntervalSeconds)
            return "The interval must be 1 to 5 minutes (60–300 seconds).";
        if (r.TimeoutSeconds is < 1 or > 30) return "The timeout must be 1–30 seconds.";
        var min = r.ExpectedStatusMin ?? 200;
        var max = r.ExpectedStatusMax ?? 399;
        if (min is < 100 or > 599 || max is < 100 or > 599 || min > max)
            return "The expected status range must be within 100–599, lowest first.";
        if (r.MaxLatencyMs is < 1) return "The latency limit must be positive.";
        return null;
    }

    private static void Apply(UptimeCheckDocument c, UptimeCheckRequest r, HttpContext http)
    {
        c.Name = r.Name!.Trim();
        c.Url = r.Url!.Trim();
        c.Method = r.Method ?? "GET";
        c.IntervalSeconds = r.IntervalSeconds ?? 60;
        c.TimeoutSeconds = r.TimeoutSeconds ?? 10;
        c.ExpectedStatusMin = r.ExpectedStatusMin ?? 200;
        c.ExpectedStatusMax = r.ExpectedStatusMax ?? 399;
        c.Keyword = string.IsNullOrEmpty(r.Keyword) ? null : r.Keyword;
        c.MaxLatencyMs = r.MaxLatencyMs;
        c.Enabled = r.Enabled ?? true;
        c.UpdatedAt = DateTime.UtcNow;
        c.UpdatedBy = http.RequireOperator().Email;
    }

    private static string? SloError(SloRequest? r)
    {
        if (r is null) return "A body is required.";
        if (string.IsNullOrWhiteSpace(r.Name)) return "Field 'name' is required.";
        if (!SloKinds.IsValid(r.Kind)) return "Field 'kind' must be 'availability' or 'latency'.";
        if (r.ObjectivePercent is not (> 0 and < 100)) return "The objective must be above 0 and below 100 percent.";
        if (r.Kind == SloKinds.Latency && r.LatencyMs is not > 0) return "A latency SLO needs 'latencyMs'.";
        if (!SloDocument.AllowedWindowDays.Contains(r.WindowDays ?? 30)) return "The window must be 7, 14, 28 or 30 days.";
        return null;
    }

    private static void Apply(SloDocument s, SloRequest r, HttpContext http)
    {
        s.Name = r.Name!.Trim();
        s.Kind = r.Kind!;
        s.ObjectivePercent = r.ObjectivePercent!.Value;
        s.LatencyMs = r.Kind == SloKinds.Latency ? r.LatencyMs : null;
        s.WindowDays = r.WindowDays ?? 30;
        s.Route = string.IsNullOrWhiteSpace(r.Route) ? null : r.Route.Trim();
        s.Method = string.IsNullOrWhiteSpace(r.Method) ? null : r.Method.Trim().ToUpperInvariant();
        s.Environment = string.IsNullOrWhiteSpace(r.Environment) ? null : r.Environment.Trim();
        s.UpdatedAt = DateTime.UtcNow;
        s.UpdatedBy = http.RequireOperator().Email;
    }

    /// <summary>An app's checks with their uptime over the last day, week and month.</summary>
    internal static async Task<List<UptimeCheckView>> UptimeViewsAsync(UptimeStore store, string appId,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var checks = await store.ListAsync(appId, ct);
        var day = await store.UptimePercentAsync(appId, now.AddDays(-1), ct);
        var week = await store.UptimePercentAsync(appId, now.AddDays(-7), ct);
        var month = await store.UptimePercentAsync(appId, now.AddDays(-30), ct);
        double? Pct(Dictionary<string, (double Percent, long Runs)> d, string id) =>
            d.TryGetValue(id, out var v) ? v.Percent : null;
        return checks.Select(c => UptimeCheckView.From(c, Pct(day, c.Id), Pct(week, c.Id), Pct(month, c.Id))).ToList();
    }

    /// <summary>
    ///     An SLO over its window: compliance, budget left and the burn rate over the last hour; with
    ///     <paramref name="series" />, the budget left after each hour of the window (the error budget chart).
    /// </summary>
    internal static async Task<SloView> StatusAsync(SloStore store, SloDocument slo, bool series, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var hours = await store.CountsAsync(slo, now.AddDays(-slo.WindowDays), now, "hour", ct);
        var total = hours.Sum(h => h.Total);
        var bad = hours.Sum(h => h.Bad);
        var lastHour = await store.CountsAsync(slo, now.AddHours(-1), now, "hour", ct);

        List<SloPoint>? points = null;
        if (series)
        {
            points = [];
            double t = 0, b = 0;
            foreach (var h in hours)
            {
                t += h.Total;
                b += h.Bad;
                points.Add(new SloPoint(h.T, SloMath.BudgetRemainingPercent(slo, t, b),
                    SloMath.CompliancePercent(h.Total, h.Bad), Math.Round(h.Total)));
            }
        }

        return new SloView(slo.Id, slo.Name, slo.Kind, slo.ObjectivePercent, slo.LatencyMs, slo.WindowDays,
            slo.Route, slo.Method, slo.Environment, Math.Round(total), Math.Round(bad),
            SloMath.CompliancePercent(total, bad), SloMath.BudgetRemainingPercent(slo, total, bad),
            SloMath.BurnRate(slo, lastHour.Sum(h => h.Total), lastHour.Sum(h => h.Bad)), points);
    }
}
