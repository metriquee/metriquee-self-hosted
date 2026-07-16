using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Endpoints;
using Metriquee.QueryApi.Reads;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Extensions;
using MongoDB.Driver;

var builder = WebApplication.CreateBuilder(args);

const string DashboardCorsPolicy = "dashboard";

builder.Services.AddOpenApi();

// Storage backends (reused from the worker pipeline).
builder.Services.AddMongo(builder.Configuration);
builder.Services.AddMinio(builder.Configuration);
builder.Services.AddElasticSearch(builder.Configuration);

// Persisted app registry (shared with the ingest API) — the single source of truth for apps/keys.
// Apps and their ingest keys are created from the dashboard via POST /api/apps; there is no static
// app config. AppRegistry resolves appId <-> ingest key entirely from this registry.
builder.Services.AddAppRegistry(builder.Configuration);
builder.Services.AddSingleton<AppRegistry>();

// Options.
builder.Services.Configure<OperatorAuthSettings>(builder.Configuration.GetSection(OperatorAuthSettings.SectionName));
builder.Services.Configure<QueryLimitsSettings>(builder.Configuration.GetSection(QueryLimitsSettings.SectionName));
builder.Services.Configure<IngestSettings>(builder.Configuration.GetSection(IngestSettings.SectionName));

// Email/password operator login: account store + session-token store (both Mongo-backed).
builder.Services.AddSingleton<OperatorUserStore>();
builder.Services.AddSingleton<OperatorSessionStore>();

// CORS so the browser dashboard (separate origin) can call the API.
builder.Services.AddCors(options => options.AddPolicy(DashboardCorsPolicy, policy =>
{
    var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"];
    policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod();
}));

// Read services.
builder.Services.AddScoped<AppReads>();
builder.Services.AddScoped<HttpReads>();
builder.Services.AddScoped<ExceptionReads>();
builder.Services.AddScoped<ExceptionIssueStore>();
builder.Services.AddScoped<MetricsReads>();
builder.Services.AddScoped<HealthReads>();
builder.Services.AddScoped<SearchReads>();

// Alerting: channel/rule stores, notification providers + dispatcher (powers the "send test" action).
builder.Services.AddAlerting();

var app = builder.Build();

app.UseCors(DashboardCorsPolicy);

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

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.MapSelfHealthEndpoints();
app.MapAuthEndpoints();
app.MapQueryEndpoints();

app.Run();

// Exposed for WebApplicationFactory-based integration tests.
public partial class Program;