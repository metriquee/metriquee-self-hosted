using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Reads;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Hosting;
using Metriquee.Shared.Jobs;
using Metriquee.Shared.Retention;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Metriquee.QueryApi.Endpoints.EndpointHelpers;

namespace Metriquee.QueryApi.Endpoints;

public static class QueryEndpoints
{
    public static WebApplication MapQueryEndpoints(this WebApplication app)
    {
        // Every route below requires an operator bearer token (separate from the ingest X-Api-Key).
        var api = app.MapGroup("/api").AddEndpointFilter<OperatorAuthFilter>();

        MapApps(api);
        MapHttp(api);
        MapExceptions(api);
        MapSearch(api);
        MapTraces(api);
        MapMetrics(api);
        MapHealth(api);
        MapLogs(api);
        AlertEndpoints.Map(api);
        DeadLetterEndpoints.Map(api);
        SystemEndpoints.Map(api);
        ClientErrorEndpoints.Map(api);
        MapAdmin(api);

        return app;
    }

    private static void MapApps(RouteGroupBuilder api)
    {
        api.MapGet("/apps", async Task<IResult> (AppReads reads, CancellationToken ct) =>
            Results.Ok(await reads.AllAsync(ct)));

        // Register a new app with its first ingest key. The full key (as a ready-to-paste connection
        // string) is in this response only; the registry keeps just its hash. The app-registry event makes
        // the ingest API accept the key at once.
        api.MapPost("/apps", async Task<IResult> (
            RegisterAppRequest? request, HttpContext http, RegisteredAppStore store, PlatformSettingsStore settings,
            AppRegistryEvents events, IngestBaseUrlResolver ingest, AuditLog audit, CancellationToken ct) =>
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Name))
                return ApiResults.BadRequest("Field 'name' is required.");

            var retention = request.Retention?.ToPolicy() ?? await settings.RetentionDefaultsAsync(ct);
            if (!retention.IsValid) return ApiResults.BadRequest(RetentionError);

            var env = string.IsNullOrWhiteSpace(request.Env) ? "prod" : request.Env.Trim();
            var (doc, rawKey) = await store.RegisterAsync(request.Name.Trim(), env, retention, ct);
            await events.PublishAsync(doc.AppId, AppRegistryChanges.AppCreated, ct);
            await audit.WriteAsync(http, AuditActions.AppCreated, doc.AppId,
                new Dictionary<string, string?> { ["name"] = doc.Name, ["key"] = doc.Keys[0].KeyId });

            return Results.Created($"/api/apps/{doc.AppId}", new RegisterAppResponse(
                doc.AppId, doc.Name, doc.Env, IngestKeyView.From(doc.Keys[0]),
                ConnectionStrings.Build(ingest.Resolve(), rawKey)));
        }).RequireRole(OperatorRoles.Admin);

        // The app's ingest keys, newest first. Only the display prefix of each key is ever returned.
        api.MapGet("/apps/{appId}/keys", (string appId, RegisteredAppStore store) =>
        {
            var app = store.ByAppId(appId);
            return app is null
                ? ApiResults.NotFound($"No registered app '{appId}'.")
                : Results.Ok(app.Keys.OrderByDescending(k => k.CreatedAt).Select(IngestKeyView.From).ToList());
        });

        // Add a key to the app (the first step of a manual rotation: new key -> update the app -> revoke
        // the old key). As at registration, the full key is in this response only.
        api.MapPost("/apps/{appId}/keys", async Task<IResult> (
            string appId, HttpContext http, RegisteredAppStore store, AppRegistryEvents events,
            IngestBaseUrlResolver ingest, AuditLog audit, CancellationToken ct) =>
        {
            var created = await store.CreateKeyAsync(appId, ct);
            if (created is not { } c) return ApiResults.NotFound($"No registered app '{appId}'.");

            await events.PublishAsync(appId, AppRegistryChanges.KeyCreated, ct);
            await audit.WriteAsync(http, AuditActions.KeyCreated, appId,
                new Dictionary<string, string?> { ["key"] = c.Key.KeyId, ["prefix"] = c.Key.Prefix });
            return Results.Created($"/api/apps/{appId}/keys/{c.Key.KeyId}", new CreatedKeyResponse(
                IngestKeyView.From(c.Key), ConnectionStrings.Build(ingest.Resolve(), c.RawKey)));
        }).RequireRole(OperatorRoles.Admin);

        // Revoke one key. It stops working at once; the app's other keys keep working.
        api.MapDelete("/apps/{appId}/keys/{keyId}", async Task<IResult> (
            string appId, string keyId, HttpContext http, RegisteredAppStore store, AppRegistryEvents events,
            AuditLog audit, CancellationToken ct) =>
        {
            var key = await store.RevokeKeyAsync(appId, keyId, ct);
            if (key is null) return ApiResults.NotFound($"No key '{keyId}' on app '{appId}'.");

            await events.PublishAsync(appId, AppRegistryChanges.KeyRevoked, ct);
            await audit.WriteAsync(http, AuditActions.KeyRevoked, appId,
                new Dictionary<string, string?> { ["key"] = key.KeyId, ["prefix"] = key.Prefix });
            return Results.Ok(IngestKeyView.From(key));
        }).RequireRole(OperatorRoles.Admin);

        // Rename an app. The appId and keys do not change — only the name does.
        api.MapPut("/apps/{appId}", async Task<IResult> (
            string appId, UpdateAppRequest? request, RegisteredAppStore store, CancellationToken ct) =>
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Name))
                return ApiResults.BadRequest("Field 'name' is required.");

            var doc = await store.RenameAsync(appId, request.Name.Trim(), ct);
            return doc is null
                ? ApiResults.NotFound($"No registered app '{appId}'.")
                : Results.Ok(new { appId = doc.AppId, name = doc.Name, env = doc.Env });
        }).RequireRole(OperatorRoles.Admin);

        // Delete an app at once: the operator types its name to confirm (?confirm=<name>). Every key is
        // revoked and the app-registry event makes the ingest API refuse them immediately; the app shows as
        // "deleting" while a worker job removes its data (Mongo, search, alert rules and history), then the
        // app itself. 202 with the job, whose progress the app list shows.
        api.MapDelete("/apps/{appId}", async Task<IResult> (
            string appId, string? confirm, HttpContext http, RegisteredAppStore store, JobStore jobs,
            AppRegistryEvents events, AuditLog audit, CancellationToken ct) =>
        {
            var app = store.ByAppId(appId);
            if (app is null) return ApiResults.NotFound($"No registered app '{appId}'.");
            if (!string.Equals(confirm?.Trim(), app.Name, StringComparison.Ordinal))
                return ApiResults.BadRequest("To delete the app, pass its exact name as 'confirm'.");

            var running = (await jobs.RecentForAppAsync(appId, ct)).FirstOrDefault(j =>
                j.Type == JobTypes.AppDelete && j.Status is JobStatuses.Queued or JobStatuses.Running);
            if (running is not null) return Results.Accepted($"/api/jobs/{running.Id}", JobView.From(running));

            await store.MarkDeletingAsync(appId, ct);
            await events.PublishAsync(appId, AppRegistryChanges.AppDeleted, ct);
            await audit.WriteAsync(http, AuditActions.AppDeleted, appId, new Dictionary<string, string?> { ["name"] = app.Name });
            var job = await jobs.EnqueueAsync(JobTypes.AppDelete, appId, ct);
            return Results.Accepted($"/api/jobs/{job.Id}", JobView.From(job));
        }).RequireRole(OperatorRoles.Admin);

        // How long each kind of the app's telemetry is kept. A change applies to data already stored too:
        // a worker job recomputes its expiry (shown with its progress), and the event makes the worker store
        // new data under the new retention at once.
        api.MapGet("/apps/{appId}/retention", async Task<IResult> (
            string appId, RegisteredAppStore store, JobStore jobs, CancellationToken ct) =>
        {
            var app = store.ByAppId(appId);
            if (app is null) return ApiResults.NotFound($"No registered app '{appId}'.");

            var job = (await jobs.RecentForAppAsync(appId, ct)).FirstOrDefault(j => j.Type == JobTypes.RetentionApply);
            return Results.Ok(new AppRetentionResponse(RetentionView.From(app.Retention),
                job is null ? null : JobView.From(job)));
        });

        api.MapPut("/apps/{appId}/retention", async Task<IResult> (
            string appId, RetentionView? request, HttpContext http, RegisteredAppStore store, JobStore jobs,
            AppRegistryEvents events, AuditLog audit, CancellationToken ct) =>
        {
            if (request is null) return ApiResults.BadRequest("A retention is required.");
            var retention = request.ToPolicy();
            if (!retention.IsValid) return ApiResults.BadRequest(RetentionError);

            var changed = await store.SetRetentionAsync(appId, retention, ct);
            if (changed is not { } c) return ApiResults.NotFound($"No registered app '{appId}'.");
            if (c.Before.Retention.ChangedFrom(retention).Count == 0)
                return Results.Ok(new AppRetentionResponse(RetentionView.From(retention), null));

            await events.PublishAsync(appId, AppRegistryChanges.SettingsChanged, ct);
            await audit.WriteAsync(http, AuditActions.RetentionChanged, appId, RetentionChanges(c.Before.Retention, retention));
            var job = await jobs.EnqueueAsync(JobTypes.RetentionApply, appId, ct);
            return Results.Ok(new AppRetentionResponse(RetentionView.From(retention), JobView.From(job)));
        }).RequireRole(OperatorRoles.Admin);

        // The retention a new app starts from (the registration form is filled with it).
        api.MapGet("/settings/retention-defaults", async (PlatformSettingsStore settings, CancellationToken ct) =>
            Results.Ok(RetentionView.From(await settings.RetentionDefaultsAsync(ct))));

        api.MapPut("/settings/retention-defaults", async Task<IResult> (
            RetentionView? request, HttpContext http, PlatformSettingsStore settings, AuditLog audit,
            CancellationToken ct) =>
        {
            if (request is null) return ApiResults.BadRequest("A retention is required.");
            var retention = request.ToPolicy();
            if (!retention.IsValid) return ApiResults.BadRequest(RetentionError);

            var before = await settings.RetentionDefaultsAsync(ct);
            await settings.SetRetentionDefaultsAsync(retention, ct);
            if (before.ChangedFrom(retention).Count > 0)
                await audit.WriteAsync(http, AuditActions.RetentionDefaultsChanged, null, RetentionChanges(before, retention));
            return Results.Ok(RetentionView.From(retention));
        }).RequireRole(OperatorRoles.Admin);

        // A background job's progress (retention change, app deletion).
        api.MapGet("/jobs/{jobId}", async Task<IResult> (string jobId, JobStore jobs, CancellationToken ct) =>
        {
            var job = await jobs.GetAsync(jobId, ct);
            return job is null ? ApiResults.NotFound($"No job '{jobId}'.") : Results.Ok(JobView.From(job));
        });

        // Which ILogger entries the app's SDK sends (category prefix → minimum level). The SDK reads them
        // from the ingest API every 60 s; the app-registry event makes the ingest API serve the change at once.
        api.MapGet("/apps/{appId}/log-levels", (string appId, RegisteredAppStore store) =>
            store.ByAppId(appId) is { IsDeleting: false } app
                ? Results.Ok(LogLevelRulesInput.View(app))
                : ApiResults.NotFound($"No registered app '{appId}'."));

        api.MapPut("/apps/{appId}/log-levels", async Task<IResult> (
            string appId, UpdateLogLevelsRequest? request, RegisteredAppStore store, AppRegistryEvents events,
            CancellationToken ct) =>
        {
            if (!LogLevelRulesInput.TryNormalize(request?.Rules, out var rules, out var error))
                return ApiResults.BadRequest(error);

            var app = await store.SetLogLevelsAsync(appId, rules, ct);
            if (app is null) return ApiResults.NotFound($"No registered app '{appId}'.");

            await events.PublishAsync(appId, AppRegistryChanges.SettingsChanged, ct);
            return Results.Ok(LogLevelRulesInput.View(app));
        }).RequireRole(OperatorRoles.Admin);

        // Back to the defaults (Information; Warning for Microsoft.* and System.*).
        api.MapDelete("/apps/{appId}/log-levels", async Task<IResult> (
            string appId, RegisteredAppStore store, AppRegistryEvents events, CancellationToken ct) =>
        {
            var app = await store.SetLogLevelsAsync(appId, null, ct);
            if (app is null) return ApiResults.NotFound($"No registered app '{appId}'.");

            await events.PublishAsync(appId, AppRegistryChanges.SettingsChanged, ct);
            return Results.Ok(LogLevelRulesInput.View(app));
        }).RequireRole(OperatorRoles.Admin);

        // Whether the app's request/response bodies are written to the search index (default on). Off: bodies
        // are still stored and shown in a request's details, only Search no longer finds text in them. Applies
        // to events stored from now on.
        api.MapGet("/apps/{appId}/search-settings", (string appId, RegisteredAppStore store) =>
            store.ByAppId(appId) is { IsDeleting: false } app
                ? Results.Ok(new SearchSettings(app.IncludeBodiesInSearch))
                : ApiResults.NotFound($"No registered app '{appId}'."));

        api.MapPut("/apps/{appId}/search-settings", async Task<IResult> (
            string appId, SearchSettings? request, RegisteredAppStore store, AppRegistryEvents events,
            CancellationToken ct) =>
        {
            if (request is null) return ApiResults.BadRequest("Field 'includeBodies' is required.");
            var app = await store.SetIncludeBodiesInSearchAsync(appId, request.IncludeBodies, ct);
            if (app is null) return ApiResults.NotFound($"No registered app '{appId}'.");

            await events.PublishAsync(appId, AppRegistryChanges.SettingsChanged, ct);
            return Results.Ok(new SearchSettings(app.IncludeBodiesInSearch));
        }).RequireRole(OperatorRoles.Admin);

        api.MapGet("/apps/{appId}/overview", async Task<IResult> (
            string appId, string? from, string? to, string? env, string? release,
            AppRegistry registry, HttpReads http, MetricsReads metrics, HealthReads health, AppReads apps,
            IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            var httpStats = await http.OverviewAsync(resolved.AppId, range, ct, env, release);
            var resources = await metrics.ResourcesAsync(resolved.AppId, range, ct, env, release);
            var healthSummary = await health.CurrentSummaryAsync(resolved.AppId, ct);
            var dropped = await apps.DroppedAsync(resolved.AppId, range, ct, env, release);

            return Results.Ok(new OverviewResponse(resolved.AppId, range.From, range.To, httpStats, healthSummary,
                resources, dropped));
        });

        // Distinct environment / release values this app has reported — powers the filter dropdowns.
        api.MapGet("/apps/{appId}/dimensions", async Task<IResult> (
            string appId, AppRegistry registry, AppReads reads, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            return Results.Ok(await reads.DimensionsAsync(resolved.AppId, ct));
        });
    }

    // "Http: 7 → 30 days" per changed kind, for the audit log.
    private static Dictionary<string, string?> RetentionChanges(RetentionPolicy before, RetentionPolicy after) =>
        before.ChangedFrom(after).ToDictionary(k => k.ToString(),
            k => $"{Days(before.DaysFor(k))} → {Days(after.DaysFor(k))}");

    private static string Days(int? days) => days is { } d ? $"{d} days" : "no limit";

    private static readonly string RetentionError =
        $"Each retention must be a number of days from {RetentionPolicy.MinDays} to {RetentionPolicy.MaxDays}, or null for no limit.";

    /// <summary>The request list's <c>status</c> and <c>tag</c> filters (shared with its export).</summary>
    internal static bool TryHttpFilters(string? status, string? tag, out StatusFilter? statusFilter,
        out (string, string)? tagFilter, out IResult error)
    {
        statusFilter = null;
        tagFilter = null;
        error = Results.Empty;
        if (!string.IsNullOrEmpty(status))
        {
            if (!StatusFilter.TryParse(status, out var parsed, out var statusError))
            {
                error = ApiResults.BadRequest(statusError!);
                return false;
            }

            statusFilter = parsed;
        }

        // tag=key:value matches requests carrying that tag (IMetriquee.SetTag).
        if (!string.IsNullOrEmpty(tag))
        {
            var colon = tag.IndexOf(':');
            if (colon <= 0 || !EventContext.IsSafeKey(tag[..colon]))
            {
                error = ApiResults.BadRequest("Parameter 'tag' must look like key:value.");
                return false;
            }

            tagFilter = (tag[..colon], tag[(colon + 1)..]);
        }

        return true;
    }

    /// <summary>The log list's level and property filters (shared with its export).</summary>
    internal static bool TryLogFilters(string? level, string? minLevel, string[]? prop,
        out IReadOnlyList<string>? levels, out IReadOnlyList<(string, string)> properties, out IResult error)
    {
        levels = null;
        properties = [];
        error = Results.Empty;
        if (!string.IsNullOrWhiteSpace(level))
        {
            var parsed = level.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(l => (Raw: l, Level: LogLevels.Normalize(l))).ToList();
            if (parsed.FirstOrDefault(p => p.Level is null) is { Raw: { } bad })
            {
                error = ApiResults.BadRequest($"Unknown level '{bad}'.");
                return false;
            }

            levels = parsed.Select(p => p.Level!).Distinct().ToList();
        }
        else if (!string.IsNullOrWhiteSpace(minLevel))
        {
            if (LogLevels.Normalize(minLevel) is not { } min)
            {
                error = ApiResults.BadRequest($"Unknown level '{minLevel}'.");
                return false;
            }

            levels = LogLevels.AtLeast(min);
        }

        if (!LogReads.TryParseProperties(prop, out var props, out var propError))
        {
            error = ApiResults.BadRequest(propError!);
            return false;
        }

        properties = props;
        return true;
    }

    private static void MapHttp(RouteGroupBuilder api)
    {
        api.MapGet("/apps/{appId}/http", async Task<IResult> (
            string appId, string? from, string? to, string? path, string? route, string? method, string? status,
            double? minDuration, string? env, string? release, string? user, string? tag, string? cursor, int? limit,
            AppRegistry registry, HttpReads http, IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            if (!TryHttpFilters(status, tag, out var statusFilter, out var tagFilter, out var filterError))
                return filterError;

            Cursor? keyset = null;
            if (Cursor.TryDecode(cursor, out var c)) keyset = c;

            var page = await http.ListAsync(resolved.AppId, range, path, route, method, statusFilter, minDuration,
                keyset, ResolveLimit(limit, limits.Value), ct, env, release, user, tagFilter);
            return Results.Ok(page);
        });

        api.MapGet("/apps/{appId}/http/series", async Task<IResult> (
            string appId, string? from, string? to, string? step, string? route, string? method, string? env,
            string? release, AppRegistry registry, HttpReads http, IOptions<QueryLimitsSettings> limits,
            CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;
            if (!StepSpec.TryParse(step, range, out var stepSpec, out var stepError))
                return ApiResults.BadRequest(stepError!);

            return Results.Ok(await http.SeriesAsync(resolved.AppId, range, stepSpec, route, method, ct, env, release));
        });

        api.MapGet("/apps/{appId}/http/{eventId}", async Task<IResult> (
            string appId, string eventId, AppRegistry registry, HttpReads http, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;

            var detail = await http.DetailAsync(resolved.AppId, eventId, ct);
            return detail is null ? ApiResults.NotFound($"No http event '{eventId}'.") : Results.Ok(detail);
        });

        api.MapGet("/apps/{appId}/endpoints", async Task<IResult> (
            string appId, string? from, string? to, string? env, string? release,
            AppRegistry registry, HttpReads http, IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            return Results.Ok(await http.EndpointsAsync(resolved.AppId, range, ct, env, release));
        });
    }

    private static void MapExceptions(RouteGroupBuilder api)
    {
        api.MapGet("/apps/{appId}/exceptions", async Task<IResult> (
            string appId, string? from, string? to, string? type, string? path, string? env, string? release,
            string? status, string? assignee, string? cursor, int? limit,
            AppRegistry registry, ExceptionReads exceptions, IOptions<QueryLimitsSettings> limits,
            CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            var page = await exceptions.GroupsAsync(resolved.AppId, range, type, path,
                OffsetCursor.Decode(cursor), ResolveLimit(limit, limits.Value), ct, env, release, status, assignee);
            return Results.Ok(page);
        });

        // Update an exception issue's workflow state (status / assignee / resolved-in-release / snooze /
        // linked issue). Operator-attributed via the M0 enabler.
        api.MapPatch("/apps/{appId}/exceptions/{groupId}", async Task<IResult> (
            string appId, string groupId, UpdateIssueRequest? request,
            HttpContext http, AppRegistry registry, ExceptionIssueStore issues, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (await issues.DescribeAsync(resolved.AppId, groupId, ct) is not (string type, string message))
                return ApiResults.NotFound($"No exception group '{groupId}'.");

            request ??= new UpdateIssueRequest(null, null, null, null, null);
            if (!string.IsNullOrEmpty(request.Status) && !ExceptionIssueStore.IsValidStatus(request.Status))
                return ApiResults.BadRequest("Status must be one of: open, resolved, ignored.");

            var updated = await issues.ApplyAsync(resolved.AppId, groupId, type, message, request,
                http.RequireOperator().Email, ct);
            return Results.Ok(ExceptionIssueStore.ToView(updated));
        }).RequireRole(OperatorRoles.Admin);

        // Append an operator comment to an exception issue.
        api.MapPost("/apps/{appId}/exceptions/{groupId}/comments", async Task<IResult> (
            string appId, string groupId, AddCommentRequest? request,
            HttpContext http, AppRegistry registry, ExceptionIssueStore issues, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (await issues.DescribeAsync(resolved.AppId, groupId, ct) is not (string type, string message))
                return ApiResults.NotFound($"No exception group '{groupId}'.");
            if (request is null || string.IsNullOrWhiteSpace(request.Text))
                return ApiResults.BadRequest("Field 'text' is required.");

            var updated = await issues.AddCommentAsync(resolved.AppId, groupId, type, message, request.Text.Trim(),
                http.RequireOperator().Email, ct);
            return Results.Ok(ExceptionIssueStore.ToView(updated));
        }).RequireRole(OperatorRoles.Admin);

        api.MapGet("/apps/{appId}/exceptions/{groupId}", async Task<IResult> (
            string appId, string groupId, string? from, string? to, string? env, string? release,
            string? cursor, int? limit,
            AppRegistry registry, ExceptionReads exceptions, IOptions<QueryLimitsSettings> limits,
            CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            Cursor? keyset = null;
            if (Cursor.TryDecode(cursor, out var c)) keyset = c;

            var detail = await exceptions.GroupDetailAsync(resolved.AppId, groupId, range, keyset,
                ResolveLimit(limit, limits.Value), ct, env, release);
            return detail is null
                ? ApiResults.NotFound($"No exception group '{groupId}' in range.")
                : Results.Ok(detail);
        });
    }

    private static void MapSearch(RouteGroupBuilder api)
    {
        // Full-text + filterable search over the Elasticsearch log-events index. Always scoped to the
        // resolved app's key server-side. `q` is full-text (with highlights); the rest are exact filters.
        // `type` is a comma list of kinds (all when absent); `minLevel` keeps log hits of that level and above.
        api.MapGet("/apps/{appId}/search", async Task<IResult> (
            string appId, string? q, string? type, string? minLevel, string? path, string? method, string? status,
            string? traceId, string? from, string? to, string? env, string? release, string? cursor, int? limit,
            AppRegistry registry, SearchReads search, IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            IReadOnlyList<string>? types = null;
            if (!string.IsNullOrWhiteSpace(type))
            {
                types = type.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(t => t.ToLowerInvariant()).Distinct().ToList();
                if (types.FirstOrDefault(t => !SearchReads.EventTypes.Contains(t)) is { } unknown)
                    return ApiResults.BadRequest(
                        $"Unknown type '{unknown}'; allowed: {string.Join(",", SearchReads.EventTypes)}.");
            }

            IReadOnlyList<string>? levels = null;
            if (!string.IsNullOrWhiteSpace(minLevel))
            {
                if (LogLevels.Normalize(minLevel) is not { } min)
                    return ApiResults.BadRequest($"Unknown level '{minLevel}'.");
                levels = LogLevels.AtLeast(min);
            }

            StatusFilter? statusFilter = null;
            if (!string.IsNullOrEmpty(status))
            {
                if (!StatusFilter.TryParse(status, out var parsed, out var statusError))
                    return ApiResults.BadRequest(statusError!);
                statusFilter = parsed;
            }

            var page = await search.SearchAsync(resolved.AppId, range, q, types, levels, path, method, statusFilter,
                traceId, env, release, cursor, ResolveLimit(limit, limits.Value), ct);
            return Results.Ok(page);
        });
    }

    private static void MapTraces(RouteGroupBuilder api)
    {
        api.MapGet("/apps/{appId}/traces/{traceId}", async Task<IResult> (
            string appId, string traceId,
            AppRegistry registry, HttpReads http, ExceptionReads exceptions, SpanReads spans, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;

            // W3C trace ids are lowercase hex; a pasted id in capitals still finds its spans.
            var httpEvents = await http.ByTraceAsync(resolved.AppId, traceId, ct);
            var exceptionEvents = await exceptions.ByTraceAsync(resolved.AppId, traceId, ct);
            var traceSpans = await spans.ByTraceAsync(resolved.AppId, traceId.ToLowerInvariant(), ct);

            if (httpEvents.Count == 0 && exceptionEvents.Count == 0 && traceSpans.Count == 0)
                return ApiResults.NotFound($"No events for traceId '{traceId}'.");

            return Results.Ok(new TraceResponse(traceId, httpEvents, exceptionEvents, traceSpans));
        });
    }

    private static void MapMetrics(RouteGroupBuilder api)
    {
        api.MapGet("/apps/{appId}/metrics", async Task<IResult> (
            string appId, string? from, string? to, string? series, string? step, string? env, string? release,
            AppRegistry registry, MetricsReads metrics, IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            if (!MetricsReads.TryParseGroups(series, out var groups, out var seriesError))
                return ApiResults.BadRequest(seriesError!);
            if (!StepSpec.TryParse(step, range, out var stepSpec, out var stepError))
                return ApiResults.BadRequest(stepError!);

            return Results.Ok(await metrics.SeriesAsync(resolved.AppId, range, groups, stepSpec, ct, env, release));
        });
    }

    private static void MapHealth(RouteGroupBuilder api)
    {
        api.MapGet("/apps/{appId}/health", async Task<IResult> (
            string appId, string? from, string? to, string? env, string? release, string? cursor, int? limit,
            AppRegistry registry, HealthReads health, IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            Cursor? keyset = null;
            if (Cursor.TryDecode(cursor, out var c)) keyset = c;

            return Results.Ok(await health.GetAsync(resolved.AppId, range, keyset,
                ResolveLimit(limit, limits.Value), ct, env, release));
        });
    }

    private static void MapLogs(RouteGroupBuilder api)
    {
        // The app's ILogger entries. `minLevel` keeps that level and more severe ones; `level` is an exact
        // comma-separated list. `prop` (repeatable) is name=value on the entry's properties.
        api.MapGet("/apps/{appId}/logs", async Task<IResult> (
            string appId, string? from, string? to, string? level, string? minLevel, string? category,
            string? q, string? traceId, [FromQuery] string[]? prop, string? env, string? release, string? cursor,
            int? limit, AppRegistry registry, LogReads logs, IOptions<QueryLimitsSettings> limits,
            CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            if (!TryLogFilters(level, minLevel, prop, out var levels, out var properties, out var filterError))
                return filterError;

            Cursor? keyset = null;
            if (Cursor.TryDecode(cursor, out var c)) keyset = c;

            return Results.Ok(await logs.ListAsync(resolved.AppId, range,
                new LogReads.Filters(levels, category, q, traceId, properties, env, release), keyset,
                ResolveLimit(limit, limits.Value), ct));
        });

        api.MapGet("/apps/{appId}/logs/categories", async Task<IResult> (
            string appId, string? from, string? to, AppRegistry registry, LogReads logs,
            IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;
            return Results.Ok(await logs.CategoriesAsync(resolved.AppId, range, ct));
        });
    }

    private static void MapAdmin(RouteGroupBuilder api)
    {
        // The build this stack is running, for the dashboard footer and bug reports.
        //
        // Deliberately inside the authenticated /api group rather than next to /healthz: an exact
        // version number is a targeting aid for anyone probing a publicly reachable instance, and
        // every consumer of it (the dashboard footer, Settings) is already signed in.
        api.MapGet("/version", (BuildInfo build) => Results.Ok(new
        {
            version = build.Version,
            revision = build.Revision
        }));

        // Settings → Connection: where apps send telemetry and the shape of the connection string they need.
        api.MapGet("/connection", (IngestBaseUrlResolver ingest) =>
        {
            var url = ingest.Resolve();
            return Results.Ok(new
            {
                ingestUrl = url,
                connectionStringFormat = ConnectionStrings.Template(url),
                configKey = "Metriquee:Sender:ConnectionString"
            });
        });

        // Settings → Storage: the default retention, each app's retention and how much it stores.
        api.MapGet("/storage", async (StorageReads storage, CancellationToken ct) =>
            Results.Ok(await storage.ReadAsync(ct)));

        // Registered apps without exposing raw keys. Key management lives in the control plane.
        api.MapGet("/admin/apps", (AppRegistry registry) => Results.Ok(
            registry.All.Select(a => new { a.AppId, a.Name }).ToList()));
    }
}