using System.ComponentModel;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Endpoints;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Reads;
using Metriquee.Shared.Alerting;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Slo;
using Metriquee.Shared.Uptime;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Metriquee.QueryApi.Mcp;

/// <summary>The tools that only read. Each mirrors a dashboard endpoint, with smaller answers.</summary>
[McpServerToolType]
public sealed class McpReadTools(McpRequest request)
{
    private const string AppHelp = "App id or name, from list_apps. May be left out when there is only one app.";
    private const string LastHelp = "How far back from now, like 30m, 24h or 7d. Default: the last hour.";
    private const string FromHelp = "Start of the range, ISO 8601 UTC. Use instead of 'last'.";
    private const string ToHelp = "End of the range, ISO 8601 UTC. Default: now.";
    private const string EnvHelp = "Only this environment, for example Production.";
    private const string ReleaseHelp = "Only this release (version).";
    private const string LimitHelp = "How many rows, 25 by default; the instance sets the maximum.";
    private const string CursorHelp = "nextCursor of the previous answer, for the next page.";

    /// <summary>More points than this per series is a chart, not an answer.</summary>
    private const int MaxPoints = 300;

    [McpServerTool(Name = "list_apps", Title = "List apps", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lists the monitored applications with their id, environment, last activity and current health.")]
    public async Task<string> ListApps(AppReads apps, CancellationToken ct)
    {
        var allowed = request.Apps().Select(a => a.AppId).ToHashSet();
        return McpRequest.Answer(new
        {
            apps = (await apps.AllAsync(ct)).Where(a => allowed.Contains(a.AppId))
                .Select(a => new { id = a.AppId, a.Name, a.Env, a.LastSeenAt, a.CurrentHealth, a.Status })
        });
    }

    [McpServerTool(Name = "get_app_overview", Title = "App overview", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Key numbers of an app over a time range: request count and rate, error rates, latency percentiles, health, CPU and memory. Also the environments and releases it reports.")]
    public async Task<string> GetAppOverview(
        HttpReads http, MetricsReads metrics, HealthReads health, AppReads apps, CancellationToken ct,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null)
    {
        var id = request.App(app);
        var range = request.Range(last, from, to);
        var overview = new OverviewResponse(id, range.From, range.To,
            await http.OverviewAsync(id, range, ct, environment, release),
            await health.CurrentSummaryAsync(id, ct),
            await metrics.ResourcesAsync(id, range, ct, environment, release),
            await apps.DroppedAsync(id, range, ct, environment, release));
        var dimensions = await apps.DimensionsAsync(id, ct);
        return McpRequest.Answer(new { overview, dimensions.Environments, dimensions.Releases });
    }

    [McpServerTool(Name = "list_exceptions", Title = "List exceptions", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lists exception groups (issues) of an app: type, message, count, first and last seen, affected endpoints, and triage state.")]
    public async Task<string> ListExceptions(ExceptionReads exceptions, CancellationToken ct,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description("Only this exception type, for example System.TimeoutException.")] string? type = null,
        [Description("Only exceptions raised on this request path.")] string? path = null,
        [Description("Triage state: open, resolved or ignored.")] string? status = null,
        [Description("Only issues assigned to this email.")] string? assignee = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null,
        [Description(LimitHelp)] int? limit = null, [Description(CursorHelp)] string? cursor = null)
    {
        var page = await exceptions.GroupsAsync(request.App(app), request.Range(last, from, to), type, path,
            OffsetCursor.Decode(cursor), request.Rows(limit), ct, environment, release, status, assignee);
        return McpRequest.Answer(page);
    }

    [McpServerTool(Name = "get_exception_group", Title = "Exception details", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("One exception group with its latest occurrences (stack trace, request, release, trace id) and the team's comments.")]
    public async Task<string> GetExceptionGroup(ExceptionReads exceptions, CancellationToken ct,
        [Description("groupId from list_exceptions.")] string groupId,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null,
        [Description("How many occurrences, 3 by default.")] int? limit = null,
        [Description(CursorHelp)] string? cursor = null)
    {
        var detail = await exceptions.GroupDetailAsync(request.App(app), groupId, request.Range(last, from, to),
            McpRequest.Keyset(cursor), request.Rows(limit ?? 3), ct, environment, release);
        return McpRequest.Answer(detail
            ?? throw new McpException($"No exception group '{groupId}' in this time range. Try a longer one."));
    }

    [McpServerTool(Name = "search_logs", Title = "Search logs", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The app's log entries, newest first, filtered by level, category, text, trace or property.")]
    public async Task<string> SearchLogs(LogReads logs, CancellationToken ct,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description("Text the message contains.")] string? text = null,
        [Description("This level and more severe ones: Trace, Debug, Information, Warning, Error or Critical.")] string? minLevel = null,
        [Description("Logger category, for example MyApp.Orders.")] string? category = null,
        [Description("Only entries of this trace.")] string? traceId = null,
        [Description("Only entries with these properties, each as name=value.")] string[]? properties = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null,
        [Description(LimitHelp)] int? limit = null, [Description(CursorHelp)] string? cursor = null)
    {
        if (!QueryEndpoints.TryLogFilters(null, minLevel, properties, out var levels, out var props, out var error))
            throw Refused(error);
        var page = await logs.ListAsync(request.App(app), request.Range(last, from, to),
            new LogReads.Filters(levels, category, text, traceId, props, environment, release),
            McpRequest.Keyset(cursor), request.Rows(limit), ct);
        return McpRequest.Answer(page);
    }

    [McpServerTool(Name = "search_events", Title = "Search everything", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Full-text search over an app's requests, exceptions, logs and health reports together. Matches are marked with <em>.")]
    public async Task<string> SearchEvents(SearchReads search, CancellationToken ct,
        [Description("Words to search for.")] string query,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description("Kinds to search: http, exception, log, health. All when left out.")] string[]? types = null,
        [Description("Log entries of this level and more severe ones.")] string? minLevel = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null,
        [Description(LimitHelp)] int? limit = null, [Description(CursorHelp)] string? cursor = null)
    {
        var kinds = types?.Select(t => t.Trim().ToLowerInvariant()).Distinct().ToList();
        if (kinds?.FirstOrDefault(t => !SearchReads.EventTypes.Contains(t)) is { } unknown)
            throw new McpException($"Unknown type '{unknown}'; allowed: {string.Join(", ", SearchReads.EventTypes)}.");
        if (!QueryEndpoints.TryLogFilters(null, minLevel, null, out var levels, out _, out var error))
            throw Refused(error);
        var page = await search.SearchAsync(request.App(app), request.Range(last, from, to), query,
            kinds is { Count: > 0 } ? kinds : null, levels, null, null, null, null, environment, release, cursor,
            request.Rows(limit), ct);
        return McpRequest.Answer(page);
    }

    [McpServerTool(Name = "list_requests", Title = "List requests", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The app's HTTP requests, newest first, filtered by path, route, method, status, duration, user or tag.")]
    public async Task<string> ListRequests(HttpReads http, CancellationToken ct,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description("Only this path.")] string? path = null,
        [Description("Only this route template, for example /orders/{id}.")] string? route = null,
        [Description("HTTP method.")] string? method = null,
        [Description("Status code or class, for example 404 or 5xx.")] string? status = null,
        [Description("Only requests that took at least this many milliseconds.")] double? minDurationMs = null,
        [Description("Only requests of this user id or email.")] string? user = null,
        [Description("Only requests with this tag, as key:value.")] string? tag = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null,
        [Description(LimitHelp)] int? limit = null, [Description(CursorHelp)] string? cursor = null)
    {
        if (!QueryEndpoints.TryHttpFilters(status, tag, out var statusFilter, out var tagFilter, out var error))
            throw Refused(error);
        var page = await http.ListAsync(request.App(app), request.Range(last, from, to), path, route, method,
            statusFilter, minDurationMs, McpRequest.Keyset(cursor), request.Rows(limit), ct, environment, release, user,
            tagFilter);
        return McpRequest.Answer(page);
    }

    [McpServerTool(Name = "get_request", Title = "Request details", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("One HTTP request: status, duration, sizes, user, tags and trace id. Headers and bodies are left out unless asked for.")]
    public async Task<string> GetRequest(HttpReads http, CancellationToken ct,
        [Description("id from list_requests.")] string requestId,
        [Description(AppHelp)] string? app = null,
        [Description("Also return the recorded headers and bodies. They can hold personal data; ask for them only when the user needs them.")] bool includeContent = false)
    {
        var detail = await http.DetailAsync(request.App(app), requestId, ct)
                     ?? throw new McpException($"No request '{requestId}'.");
        if (!includeContent)
            detail = detail with { Headers = new Dictionary<string, string?[]>(), RequestBody = null, ResponseBody = null };
        return McpRequest.Answer(detail);
    }

    [McpServerTool(Name = "list_endpoints", Title = "List endpoints", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The app's endpoints (route and method) with request count, error rates and latency percentiles over a time range.")]
    public async Task<string> ListEndpoints(HttpReads http, CancellationToken ct,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description("Only routes that contain this text.")] string? route = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null,
        [Description(LimitHelp)] int? limit = null)
    {
        var all = (await http.EndpointsAsync(request.App(app), request.Range(last, from, to), ct, environment, release))
            .Where(e => string.IsNullOrEmpty(route) || e.Route.Contains(route, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return McpRequest.Answer(new { total = all.Count, endpoints = all.Take(request.Rows(limit)) });
    }

    [McpServerTool(Name = "get_trace", Title = "Trace", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Everything recorded under one trace id: requests, exceptions and OpenTelemetry spans.")]
    public async Task<string> GetTrace(HttpReads http, ExceptionReads exceptions, SpanReads spans, CancellationToken ct,
        [Description("The trace id (32 hex characters).")] string traceId, [Description(AppHelp)] string? app = null)
    {
        var id = request.App(app);
        var rows = request.Rows(int.MaxValue);
        var requests = await http.ByTraceAsync(id, traceId, ct);
        var errors = await exceptions.ByTraceAsync(id, traceId, ct);
        var all = await spans.ByTraceAsync(id, traceId.ToLowerInvariant(), ct);
        if (requests.Count == 0 && errors.Count == 0 && all.Count == 0)
            throw new McpException($"No events for trace '{traceId}'.");
        return McpRequest.Answer(new
        {
            traceId, spanCount = all.Count,
            requests = requests.Take(rows), exceptions = errors.Take(rows), spans = all.Take(rows)
        });
    }

    [McpServerTool(Name = "get_metrics", Title = "Metrics", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Time series of the app's runtime and host metrics, such as CPU, memory, garbage collection (.NET) and event loop delay (Node.js). Steps without data are left out.")]
    public async Task<string> GetMetrics(MetricsReads metrics, CancellationToken ct,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description("Metric groups. All when left out; a wrong one is answered with the list.")] string[]? groups = null,
        [Description("Time between points, like 1m, 5m or 1h. Chosen by the range when left out.")] string? step = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null)
    {
        var range = request.Range(last, from, to);
        if (!MetricsReads.TryParseGroups(groups is null ? null : string.Join(',', groups), out var parsed, out var error)
            || !StepSpec.TryParse(step, range, out var spec, out error))
            throw new McpException(error!);
        if ((range.To - range.From) / spec.Size > MaxPoints)
            throw new McpException($"'step' is too small for this range: at most {MaxPoints} points per series.");
        var answer = await metrics.SeriesAsync(request.App(app), range, parsed, spec, ct, environment, release);
        // The chart needs the empty steps; for a model they are only length.
        return McpRequest.Answer(answer with
        {
            Series = answer.Series.ToDictionary(s => s.Key,
                IReadOnlyList<SeriesPoint> (s) => s.Value.Where(p => p.V is not null).ToList())
        });
    }

    [McpServerTool(Name = "get_health", Title = "Health", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The app's current health and its health reports over a time range, with the state of each check.")]
    public async Task<string> GetHealth(HealthReads health, CancellationToken ct,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description(EnvHelp)] string? environment = null, [Description(ReleaseHelp)] string? release = null,
        [Description("How many reports, 5 by default.")] int? limit = null,
        [Description(CursorHelp)] string? cursor = null) =>
        McpRequest.Answer(await health.GetAsync(request.App(app), request.Range(last, from, to),
            McpRequest.Keyset(cursor), request.Rows(limit ?? 5), ct, environment, release));

    [McpServerTool(Name = "list_uptime_checks", Title = "Uptime checks", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The app's uptime checks with their current state and uptime over the last day, week and month.")]
    public async Task<string> ListUptimeChecks(UptimeStore store, CancellationToken ct,
        [Description(AppHelp)] string? app = null) =>
        McpRequest.Answer(new { checks = await UptimeSloEndpoints.UptimeViewsAsync(store, request.App(app), ct) });

    [McpServerTool(Name = "list_slos", Title = "SLOs", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The app's service level objectives: compliance, error budget left and the burn rate over the last hour.")]
    public async Task<string> ListSlos(SloStore store, CancellationToken ct, [Description(AppHelp)] string? app = null)
    {
        var views = new List<object>();
        foreach (var slo in await store.ListAsync(request.App(app), ct))
            views.Add(await UptimeSloEndpoints.StatusAsync(store, slo, false, ct));
        return McpRequest.Answer(new { slos = views });
    }

    [McpServerTool(Name = "get_alert_history", Title = "Alert history", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Alerts that fired or recovered for an app, newest first. Needs the admin role.")]
    public async Task<string> GetAlertHistory(AlertHistoryStore store, CancellationToken ct,
        [Description(AppHelp)] string? app = null, [Description(LastHelp)] string? last = null,
        [Description(FromHelp)] string? from = null, [Description(ToHelp)] string? to = null,
        [Description(LimitHelp)] int? limit = null, [Description(CursorHelp)] string? cursor = null) =>
        McpRequest.Answer(await AlertEndpoints.HistoryPageAsync(store, request.App(app),
            request.Range(last, from, to), cursor, request.Rows(limit), ct));

    // The shared filter parsers answer with a problem result; its detail is the message.
    private static McpException Refused(IResult error) =>
        new((error as Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult)?.ProblemDetails.Detail
            ?? "A parameter is not valid.");
}
