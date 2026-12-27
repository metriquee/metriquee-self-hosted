using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Endpoints;
using Metriquee.QueryApi.Mcp;
using Metriquee.QueryApi.Reads;
using Metriquee.QueryApi.Storage;
using Metriquee.QueryApi;
using Metriquee.Shared.Diagnostics;
using Metriquee.Shared.Extensions;
using Metriquee.Shared.Hosting;
using Metriquee.Shared.Logging;
using Metriquee.Shared.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;

if (HealthcheckCommand.TryRun(args, HealthEndpoints.LivePath) is { } healthcheckExitCode) return healthcheckExitCode;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformLogging("query-api");
builder.AddPlatformMetrics("metriquee-query-api");

builder.Services.AddOpenApi();
// Request models carry length limits as attributes; violations become 400 with per-field errors.
builder.Services.AddValidation();

// Storage backends (reused from the worker pipeline).
builder.Services.AddMongo(builder.Configuration);
builder.Services.AddElasticSearch(builder.Configuration);

// Persisted app registry (shared with the ingest API) — the single source of truth for apps/keys.
// Apps and their ingest keys are created from the dashboard via POST /api/apps; there is no static
// app config. AppRegistry resolves appId <-> ingest key entirely from this registry.
builder.Services.AddAppRegistry(builder.Configuration);
builder.Services.AddSingleton<AppRegistry>();
// App/key changes are announced on RabbitMQ so the ingest API and worker reload their key cache at once.
builder.Services.AddRabbitMq(builder.Configuration);
builder.Services.AddSingleton<DeadLetterQueues>();
builder.Services.AddSelfHealthChecks();
builder.Services.AddSingleton<AppRegistryEvents>();

// Options.
builder.Services.Configure<OperatorAuthSettings>(builder.Configuration.GetSection(OperatorAuthSettings.SectionName));
builder.Services.Configure<QueryLimitsSettings>(builder.Configuration.GetSection(QueryLimitsSettings.SectionName));
builder.Services.Configure<IngestSettings>(builder.Configuration.GetSection(IngestSettings.SectionName));
// The ingest URL in a connection string follows the request when Ingest__BaseUrl is unset,
// so the resolver needs the current HttpContext.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IngestBaseUrlResolver>();

// Email/password operator login: account store + session-token store (both Mongo-backed).
builder.Services.AddSingleton<OperatorUserStore>();
builder.Services.AddSingleton<BodyStore>();
builder.Services.AddSingleton<OperatorSessionStore>();
builder.Services.AddSingleton<ApiTokenStore>();
builder.Services.AddSingleton<Metriquee.Shared.Uptime.UptimeStore>();
builder.Services.AddSingleton<Metriquee.Shared.Slo.SloStore>();
builder.Services.AddSingleton<Metriquee.QueryApi.Auth.Sso.SsoSettingsStore>();
builder.Services.AddSingleton<Metriquee.QueryApi.Auth.Sso.SsoLoginStore>();
builder.Services.AddSingleton<Metriquee.QueryApi.Auth.Sso.OidcClient>();
builder.Services.AddHttpClient(Metriquee.QueryApi.Auth.Sso.OidcClient.HttpClientName,
    http => http.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<OperatorInviteStore>();
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddSingleton<ClientErrorThrottle>();
// Audit log: sign-ins, accounts, apps, keys, retention and secret reveals, kept one year.
builder.Services.AddSingleton<AuditLog>();

// No CORS policy: the dashboard reaches this API same-origin, through its own
// nginx in Docker and through the Vite proxy in dev. Browsers therefore never
// send a cross-origin request here, and not answering one is the safer default.

// Read services.
builder.Services.AddScoped<AppReads>();
builder.Services.AddScoped<HttpReads>();
builder.Services.AddScoped<ExceptionReads>();
builder.Services.AddScoped<ExceptionIssueStore>();
builder.Services.AddScoped<MetricsReads>();
builder.Services.AddScoped<HealthReads>();
builder.Services.AddScoped<SearchReads>();
builder.Services.AddScoped<LogReads>();
builder.Services.AddScoped<SpanReads>();
builder.Services.AddScoped<SystemLogReads>();
// System status: checks every service, dependency and the host; one shared result every 10 s.
builder.Services.Configure<SystemStatusSettings>(builder.Configuration.GetSection(SystemStatusSettings.SectionName));
builder.Services.AddHttpClient(SystemStatusReads.HttpClientName);
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SystemStatusReads>();
builder.Services.AddScoped<StorageReads>();

// Alerting: channel/rule stores, notification providers + dispatcher (powers the "send test" action).
builder.Services.AddAlerting(builder.Configuration);

// MCP for AI assistants (/mcp) with its OAuth server; off until a superadmin turns it on.
builder.Services.AddMetriqueeMcp(builder.Configuration);

// Behind the dashboard nginx. X-Forwarded-* is honoured only from trusted proxies (own Docker network +
// TRUSTED_PROXIES), so client IP (sign-in limits), scheme (Secure cookie) and host cannot be faked.
builder.Services.AddTrustedForwardedHeaders(builder.Configuration);

var app = builder.Build();

app.UseForwardedHeaders();

// Map storage outages to a retryable 503 instead of a 500.
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (Exception ex) when (ex is MongoException or TimeoutException
                                   or Elastic.Transport.TransportException or ElasticsearchUnavailableException)
    {
        var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "Storage error handling {Method} {Path}", context.Request.Method, context.Request.Path);

        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(new
            {
                title = "Storage Unavailable",
                status = 503,
                detail = "A storage backend is temporarily unavailable; retry shortly."
            });
        }
    }
});

// State-changing requests from another site are refused (backs up the SameSite=Strict session cookie).
app.UseMiddleware<OriginCheckMiddleware>();
// /mcp: 404 while MCP is off, then a Bearer token (OAuth or a personal API token).
app.UseMiddleware<McpAccessMiddleware>();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.MapMetriqueeHealth();
app.MapPlatformMetrics();
SystemEndpoints.MapInternal(app);
app.MapAuthEndpoints();
app.MapSsoEndpoints();
app.MapUserEndpoints();
app.MapQueryEndpoints();
app.MapUptimeSloEndpoints();
app.MapExportEndpoints();
app.MapMcpEndpoints();
app.MapMcpOAuthEndpoints();
app.MapMetriqueeMcp();

app.Run();
return 0;

// Exposed for WebApplicationFactory-based integration tests.
public partial class Program;