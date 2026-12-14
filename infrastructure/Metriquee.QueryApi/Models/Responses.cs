using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Metriquee.QueryApi.Auth;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Jobs;
using Metriquee.Shared.Retention;

namespace Metriquee.QueryApi.Models;

// ---- Apps ----
public sealed record AppSummary(
    string AppId,
    string Name,
    string Env,
    DateTime CreatedAt,
    DateTimeOffset? LastSeenAt,
    string? CurrentHealth,
    string Status,
    JobView? DeleteJob);

// Registration request body for POST /api/apps. Without a retention the app starts from the defaults.
public sealed record RegisterAppRequest(
    [property: StringLength(InputLimits.Name)] string Name,
    [property: StringLength(InputLimits.Short)] string? Env,
    RetentionView? Retention = null);

// Days each kind of telemetry is kept; null keeps it without limit.
public sealed record RetentionView(int? Http, int? Exceptions, int? Metrics, int? Health, int? Logs)
{
    public static RetentionView From(RetentionPolicy p) =>
        new(p.HttpDays, p.ExceptionDays, p.MetricsDays, p.HealthDays, p.LogDays);

    public RetentionPolicy ToPolicy() => new()
    {
        HttpDays = Http, ExceptionDays = Exceptions, MetricsDays = Metrics, HealthDays = Health, LogDays = Logs
    };
}

// A background job (retention change, app deletion) as the dashboard follows it.
public sealed record JobView(
    string Id,
    string Type,
    string AppId,
    string Status,
    int StepsDone,
    int StepsTotal,
    string? CurrentStep,
    string? Error,
    DateTime CreatedAt,
    DateTime? FinishedAt)
{
    public static JobView From(JobDocument j) =>
        new(j.Id, j.Type, j.AppId, j.Status, j.StepsDone, j.StepsTotal, j.CurrentStep, j.Error, j.CreatedAt, j.FinishedAt);
}

// GET /api/storage: instance defaults, every app's retention and estimated storage (Settings → Storage).
public sealed record StorageResponse(
    RetentionView Defaults,
    IReadOnlyList<AppStorage> Apps,
    StorageTotals Totals,
    bool SearchAvailable);

public sealed record AppStorage(
    string AppId,
    string Name,
    string Env,
    RetentionView Retention,
    long MongoDocs,
    long MongoBytes,
    long SearchDocs,
    long SearchBytes,
    JobView? Job);

// Mongo bytes are storage + indexes on disk; search bytes are primary store size.
public sealed record StorageTotals(long MongoDocs, long MongoBytes, long SearchDocs, long SearchBytes);

// GET/PUT /api/apps/{appId}/retention: the app's retention and the job applying the latest change, if any.
public sealed record AppRetentionResponse(RetentionView Retention, JobView? Job);

// One ingest key as the dashboard sees it: never the key itself, only its display prefix.
public sealed record IngestKeyView(
    string KeyId,
    string Prefix,
    DateTime CreatedAt,
    DateTime? RevokedAt,
    DateTime? LastUsedAt,
    bool Active)
{
    public static IngestKeyView From(Metriquee.Shared.Apps.IngestKeyDocument k) =>
        new(k.KeyId, k.Prefix, k.CreatedAt, k.RevokedAt, k.LastUsedAt, k.IsActive);
}

// POST /api/apps — the connection string holds the full key and is returned only here.
public sealed record RegisterAppResponse(
    string AppId,
    string Name,
    string Env,
    IngestKeyView Key,
    string ConnectionString);

// POST /api/apps/{appId}/keys — the connection string holds the full key and is returned only here.
public sealed record CreatedKeyResponse(IngestKeyView Key, string ConnectionString);

// Rename request body for PUT /api/apps/{appId}. The connection string / appId stay immutable.
public sealed record UpdateAppRequest([property: StringLength(InputLimits.Name)] string Name);

// GET/PUT /api/apps/{appId}/log-levels: which ILogger entries the app's SDK sends.
public sealed record LogLevelRuleView(string Category, string Level);

public sealed record LogLevelsResponse(long Version, bool IsDefault, IReadOnlyList<LogLevelRuleView> Rules);

public sealed record UpdateLogLevelsRequest(List<LogLevelRuleView>? Rules);

// Distinct tag values an app has reported, for dashboard filter dropdowns.
public sealed record DimensionsResponse(
    IReadOnlyList<string> Environments,
    IReadOnlyList<string> Releases);

// ---- Auth ----
// Login/register request body for POST /api/auth/{login,register}.
public sealed record AuthRequest(
    [property: StringLength(InputLimits.Email)] string Email,
    [property: StringLength(PasswordRules.MaxLength)] string Password);

public sealed record AcceptInviteRequest([property: StringLength(PasswordRules.MaxLength)] string Password);

public sealed record ChangePasswordRequest(
    [property: StringLength(PasswordRules.MaxLength)] string CurrentPassword,
    [property: StringLength(PasswordRules.MaxLength)] string NewPassword);

public sealed record CreateInviteRequest(
    [property: StringLength(InputLimits.Email)] string Email,
    [property: StringLength(InputLimits.Short)] string Role);

/// <summary>Either field may be left out to keep its current value.</summary>
public sealed record UpdateUserRequest([property: StringLength(InputLimits.Short)] string? Role, bool? Disabled);

/// <summary>A successful sign-in. The session itself is in the httpOnly cookie, never in the body.</summary>
public sealed record AuthResponse(string Email, DateTimeOffset ExpiresAt);

// GET /api/auth/me
public sealed record MeResponse(string Email, string Role);

/// <summary>What an invite or password-reset link is for, shown before the password is set.</summary>
public sealed record InviteInfoResponse(string Kind, string Email, string Role, DateTime ExpiresAt);

/// <summary>One open login session; <c>Current</c> marks the one making the request.</summary>
public sealed record SessionView(string Id, string? UserAgent, string? Ip, DateTime CreatedAt, DateTime LastSeenAt,
    DateTime ExpiresAt, bool Current);

/// <summary>A personal API token, without its value.</summary>
public sealed record ApiTokenView(string Id, string Name, bool ReadOnly, DateTime CreatedAt, DateTime? ExpiresAt,
    DateTime? LastUsedAt);

/// <summary>A new API token. <c>Token</c> is the raw value, returned only here.</summary>
public sealed record CreatedApiTokenResponse(ApiTokenView Info, string Token);

/// <summary><c>ExpiresInDays</c>: 30, 90, 365, or null for never.</summary>
public sealed record CreateApiTokenRequest(
    [property: StringLength(ApiTokenStore.MaxNameLength)] string? Name, int? ExpiresInDays, bool ReadOnly);

/// <summary>Whether the sign-in screen offers "Sign in with {DisplayName}".</summary>
public sealed record SsoStatusResponse(bool Enabled, string? DisplayName);

/// <summary>The SSO settings; the client secret is masked. <c>RedirectUri</c> is what to register at the provider.</summary>
public sealed record SsoSettingsView(bool Enabled, string DisplayName, string Authority, string ClientId,
    string? ClientSecret, string NewUsers, IReadOnlyList<string> AllowedDomains, bool PasswordForEveryone,
    string RedirectUri, DateTime? UpdatedAt, string? UpdatedBy);

/// <summary>A null or masked <c>ClientSecret</c> keeps the stored one.</summary>
public sealed record SsoSettingsRequest(
    bool Enabled,
    [property: StringLength(InputLimits.Short)] string? DisplayName,
    [property: StringLength(500)] string? Authority,
    [property: StringLength(500)] string? ClientId,
    [property: StringLength(2000)] string? ClientSecret,
    [property: StringLength(InputLimits.Short)] string? NewUsers,
    List<string>? AllowedDomains,
    bool PasswordForEveryone = true);

public sealed record OperatorUserView(string Email, string Role, bool Disabled, DateTime CreatedAt);

public sealed record PendingInviteView(string Id, string Email, string Role, string CreatedBy, DateTime CreatedAt,
    DateTime ExpiresAt);

public sealed record UsersResponse(IReadOnlyList<OperatorUserView> Users, IReadOnlyList<PendingInviteView> Invites);

/// <summary>A new link. The token is returned only here; the dashboard builds the URL from it.</summary>
public sealed record CreatedLinkResponse(string Id, string Kind, string Email, string Role, DateTime ExpiresAt,
    string Token);

/// <summary>Whether the sign-in screen may offer registration, and whether this is first-run setup.</summary>
public sealed record AuthStatusResponse(bool RegistrationOpen, bool SetupRequired);

// ---- Shared value objects ----
public sealed record Percentiles(double P50, double P95, double P99);

public sealed record StatusClasses(
    [property: JsonPropertyName("1xx")] long OneXx,
    [property: JsonPropertyName("2xx")] long TwoXx,
    [property: JsonPropertyName("3xx")] long ThreeXx,
    [property: JsonPropertyName("4xx")] long FourXx,
    [property: JsonPropertyName("5xx")] long FiveXx);

// ---- Overview ----
public sealed record OverviewResponse(
    string AppId,
    DateTimeOffset From,
    DateTimeOffset To,
    HttpOverview Http,
    HealthSummary? Health,
    ResourceSummary? Resources,
    // Events the app's SDK dropped in the range (queue full while the platform was unreachable).
    DroppedEvents? Dropped = null);

public sealed record DroppedEvents(long Count, DateTimeOffset LastAt);

public sealed record HttpOverview(
    long Count,
    // Requests per second over the range's last minute, and over its busiest minute.
    double RpsLastMinute,
    double RpsPeak,
    double ErrorRate5xx,
    double ErrorRate4xx,
    Percentiles LatencyMs,
    StatusClasses StatusClasses);

public sealed record HealthSummary(string Status, DateTimeOffset AsOf);

public sealed record ResourceSummary(
    double? CpuPercentAvg,
    double? CpuPercentMax,
    double? WorkingSetBytesAvg,
    double? WorkingSetBytesMax);

// ---- HTTP ----
public record HttpListItem(
    string Id,
    DateTimeOffset Timestamp,
    string Path,
    string Route,
    string Method,
    int StatusCode,
    double DurationMs,
    string TraceId,
    string? Environment = null,
    string? Release = null,
    EventUser? User = null);

public sealed record HttpDetail(
    string Id,
    DateTimeOffset Timestamp,
    string Path,
    string Method,
    int StatusCode,
    double DurationMs,
    string TraceId,
    IReadOnlyDictionary<string, string?[]> Headers,
    long? RequestSizeBytes,
    long? ResponseSizeBytes,
    string? RequestBody,
    string? ResponseBody,
    string? Environment = null,
    string? Release = null,
    string? Host = null,
    // "full", "truncated", "binary", "too_large", "unmaskable"; null from older SDKs.
    string? RequestBodyStatus = null,
    string? ResponseBodyStatus = null,
    string? RequestContentType = null,
    string? ResponseContentType = null,
    // Set by the app with IMetriquee.SetUser / SetTag.
    EventUser? User = null,
    IReadOnlyDictionary<string, string>? Tags = null,
    // How many requests this sampled one stands for (1 / the SDK's sample rate); null when not sampled.
    double? Weight = null);

// One route (template, or the normalized path when no routed endpoint ran) and method.
public sealed record EndpointAggregate(
    string Route,
    string Method,
    long Count,
    StatusClasses StatusClasses,
    // Shares of the endpoint's requests that answered 4xx and 5xx, in percent.
    double ClientErrorPct,
    double ServerErrorPct,
    Percentiles LatencyMs,
    // Requests per second averaged over the minutes that had requests; null when they are no longer known
    // (minute rollups are kept 30 days).
    double? ActiveRps,
    // Mean response body size in bytes over requests that reported one; null when none did.
    double? AvgResponseBytes = null);

// ---- Exceptions ----
public sealed record EndpointRef(string? Route, string? Method);

public sealed record ExceptionGroup(
    string GroupId,
    string Type,
    string Message,
    long Count,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen,
    IReadOnlyList<EndpointRef> AffectedEndpoints,
    // Workflow state (M2). Defaults describe an untriaged issue (no issue row yet).
    string Status = "open",
    string? AssigneeEmail = null,
    string? ResolvedInRelease = null,
    string? RegressedInRelease = null,
    DateTimeOffset? IgnoredUntil = null,
    string? LinkedIssueUrl = null);

// One operator comment on an exception issue.
public sealed record IssueComment(string Author, string Text, DateTimeOffset At);

// PATCH /api/apps/{appId}/exceptions/{groupId} — all fields optional; only provided ones change.
// Assignee/LinkedIssueUrl: null = leave as-is, "" = clear.
public sealed record UpdateIssueRequest(
    [property: StringLength(InputLimits.Short)] string? Status,
    [property: StringLength(InputLimits.Email)] string? Assignee,
    [property: StringLength(InputLimits.Name)] string? ResolvedInRelease,
    DateTimeOffset? IgnoredUntil,
    [property: StringLength(InputLimits.Url)] string? LinkedIssueUrl);

// POST /api/apps/{appId}/exceptions/{groupId}/comments
public sealed record AddCommentRequest([property: StringLength(InputLimits.Comment)] string Text);

// Returned by the issue mutation endpoints — the merged workflow state after the change.
public sealed record IssueView(
    string Status,
    string? AssigneeEmail,
    string? ResolvedInRelease,
    string? RegressedInRelease,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset? IgnoredUntil,
    string? LinkedIssueUrl,
    IReadOnlyList<IssueComment> Comments,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy);

public sealed record InnerExceptionView(
    string Type,
    string Message,
    string? StackTrace,
    InnerExceptionView? InnerException);

public sealed record ExceptionOccurrence(
    string Id,
    DateTimeOffset Timestamp,
    string TraceId,
    string? Path,
    string? Method,
    string Type,
    string Message,
    string StackTrace,
    InnerExceptionView? InnerException,
    string? Environment = null,
    string? Release = null,
    EventUser? User = null,
    IReadOnlyDictionary<string, string>? Tags = null,
    // Sent with IMetriquee.CaptureException (the app handled it) rather than unhandled.
    bool Handled = false);

public sealed record ExceptionGroupDetail(
    ExceptionGroup Group,
    IReadOnlyList<ExceptionOccurrence> Occurrences,
    string? NextCursor,
    IReadOnlyList<IssueComment> Comments);

// ---- Search (M3, Elasticsearch) ----
// One hit from the log-events full-text index. Highlights are HTML-marked snippets (<em>…</em>) from
// the matched SearchText, present only when a `q` was supplied and the term matched.
public sealed record SearchHit(
    string Id,
    DateTimeOffset Timestamp,
    string EventType,
    string? TraceId,
    string? Path,
    string? Method,
    int? StatusCode,
    double? DurationMs,
    string? ExceptionType,
    string? ExceptionMessage,
    string? Environment,
    string? Release,
    string? Host,
    IReadOnlyList<string> Highlights,
    string? Level = null,
    string? Category = null);

// ---- Traces ----
public sealed record TraceResponse(
    string TraceId,
    IReadOnlyList<HttpListItem> HttpEvents,
    IReadOnlyList<ExceptionOccurrence> Exceptions,
    IReadOnlyList<SpanView> Spans);

// One OpenTelemetry span of a trace. Start is the span's start; ids are W3C hex.
public sealed record SpanView(
    string SpanId,
    string? ParentSpanId,
    string Name,
    string Kind,
    DateTimeOffset Start,
    double DurationMs,
    string Status,
    string? StatusMessage,
    string? Service,
    string? Scope,
    string? Environment,
    string? Release,
    string? Host,
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<SpanEventView>? Events);

public sealed record SpanEventView(DateTimeOffset Timestamp, string Name, IReadOnlyDictionary<string, string>? Attributes);

// ---- Metrics ----
public sealed record SeriesPoint(DateTimeOffset T, double? V);

// GET /api/apps/{appId}/http/series: one point per step bucket. Latency is null in a bucket without requests.
public sealed record HttpSeriesPoint(
    DateTimeOffset T, long Count, long Errors4xx, long Errors5xx, double? P50, double? P95, double? P99);

public sealed record HttpSeriesResponse(string Step, IReadOnlyList<HttpSeriesPoint> Points);

public sealed record MetricsResponse(
    string Step,
    IReadOnlyDictionary<string, IReadOnlyList<SeriesPoint>> Series);

// ---- Health ----
public sealed record HealthEntryView(
    string Status,
    string? Description,
    string? ExceptionMessage,
    IReadOnlyDictionary<string, object?>? Data,
    string Duration,
    int? IntervalSeconds,
    DateTimeOffset? LastCheckedAt);

public sealed record HealthSnapshot(
    string Status,
    DateTimeOffset AsOf,
    string Category,
    IReadOnlyDictionary<string, HealthEntryView> Entries);

public sealed record HealthTimelinePoint(
    DateTimeOffset Timestamp,
    string Category,
    string Status,
    IReadOnlyDictionary<string, string>? Entries);

public sealed record HealthResponse(
    HealthSnapshot? Current,
    IReadOnlyList<HealthTimelinePoint> Timeline,
    string? NextCursor);
// ---- Logs ----
public sealed record LogEntry(
    string Id,
    DateTimeOffset Timestamp,
    string Level,
    string Category,
    string Message,
    string? MessageTemplate,
    int? EventId,
    string? EventName,
    IReadOnlyDictionary<string, string?>? Properties,
    string? ExceptionType,
    string? Exception,
    string? TraceId,
    string? SpanId,
    string? Environment,
    string? Release,
    string? Host);

// GET/PUT /api/apps/{appId}/search-settings
public sealed record SearchSettings(bool IncludeBodies);

// ---- Uptime checks ----
public sealed record UptimeCheckRequest(
    [property: StringLength(InputLimits.Short)] string? Name,
    [property: StringLength(2000)] string? Url,
    [property: StringLength(8)] string? Method,
    int? IntervalSeconds,
    int? TimeoutSeconds,
    int? ExpectedStatusMin,
    int? ExpectedStatusMax,
    [property: StringLength(200)] string? Keyword,
    int? MaxLatencyMs,
    bool? Enabled);

/// <summary>A check with its state and uptime over the last day, week and 30 days (null: no runs then).</summary>
public sealed record UptimeCheckView(string Id, string Name, string Url, string Method, int IntervalSeconds,
    int TimeoutSeconds, int ExpectedStatusMin, int ExpectedStatusMax, string? Keyword, int? MaxLatencyMs,
    bool Enabled, string Status, DateTime? StatusSince, DateTime? LastCheckedAt, int? LastStatusCode,
    double? LastLatencyMs, string? LastError, DateTime? CertExpiresAt, double? Uptime24h, double? Uptime7d,
    double? Uptime30d)
{
    public static UptimeCheckView From(Metriquee.Shared.Uptime.UptimeCheckDocument c, double? day, double? week,
        double? month) => new(c.Id, c.Name, c.Url, c.Method, c.IntervalSeconds, c.TimeoutSeconds,
        c.ExpectedStatusMin, c.ExpectedStatusMax, c.Keyword, c.MaxLatencyMs, c.Enabled, c.Status, c.StatusSince,
        c.LastCheckedAt, c.LastStatusCode, c.LastLatencyMs, c.LastError, c.CertExpiresAt, day, week, month);
}

public sealed record UptimeRunView(DateTime At, bool Up, int? StatusCode, double? LatencyMs, string? Error);

public sealed record UptimeOutageView(DateTime StartedAt, DateTime? EndedAt, string? Reason);

public sealed record UptimeHistoryResponse(IReadOnlyList<UptimeRunView> Runs, IReadOnlyList<UptimeOutageView> Outages);

// ---- SLOs ----
public sealed record SloRequest(
    [property: StringLength(InputLimits.Short)] string? Name,
    [property: StringLength(InputLimits.Short)] string? Kind,
    double? ObjectivePercent,
    int? LatencyMs,
    int? WindowDays,
    [property: StringLength(500)] string? Route,
    [property: StringLength(16)] string? Method,
    [property: StringLength(InputLimits.Short)] string? Environment);

/// <summary>One hour of the error budget chart: budget left so far in the window, and that hour's compliance.</summary>
public sealed record SloPoint(DateTime T, double? BudgetRemainingPercent, double? CompliancePercent, double Requests);

/// <summary>
///     An SLO and how it stands over its window. <c>BurnRate1h</c>: how fast the last hour spends the budget (1 spends
///     exactly the budget over the window). <c>Series</c> only on the single-SLO read.
/// </summary>
public sealed record SloView(string Id, string Name, string Kind, double ObjectivePercent, int? LatencyMs,
    int WindowDays, string? Route, string? Method, string? Environment, double Requests, double BadRequests,
    double? CompliancePercent, double? BudgetRemainingPercent, double? BurnRate1h, IReadOnlyList<SloPoint>? Series);
