using Metriquee.IngestApi.Auth;
using Metriquee.IngestApi.Diagnostics;
using Metriquee.IngestApi.Endpoints;
using Metriquee.IngestApi;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Diagnostics;
using Metriquee.Shared.Extensions;
using Metriquee.Shared.Hosting;
using Metriquee.Shared.Logging;
using Microsoft.Extensions.Diagnostics.HealthChecks;

if (HealthcheckCommand.TryRun(args, HealthEndpoints.LivePath) is { } healthcheckExitCode) return healthcheckExitCode;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformLogging("ingest-api");
builder.AddPlatformMetrics("metriquee-ingest-api", IngestStats.MeterName);

// One ingest request may carry at most 10 MB (the SDK splits batches well below this; nginx in front
// enforces the same limit). Larger bodies are rejected with 413 before they are read. The request
// decompression middleware applies the same limit to the decompressed body, so a small gzip bomb is 413 too.
const long maxRequestBodyBytes = 10 * 1024 * 1024;
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = maxRequestBodyBytes);

builder.Services.AddOpenApi();
builder.Services.AddRabbitMq(builder.Configuration);
// Accept ingest keys registered at runtime (shared persisted registry, cached in-memory). All keys are
// loaded before the first request; app/key changes from the query API arrive as RabbitMQ events and
// reload the cache at once, so a new key works (and a deleted one stops working) immediately.
builder.Services.AddAppRegistry(builder.Configuration);
builder.Services.AddAppRegistryChangeListener();
// Each key's "last used" time, written to the registry at most once a minute per key.
builder.Services.AddSingleton<KeyUsageTracker>();
builder.Services.AddHostedService<KeyUsageFlushService>();
builder.Services.AddIngestRateLimiting(builder.Configuration);
builder.Services.AddSingleton<IngestStats>();
// gzip only (IngestKeyMiddleware rejects other encodings with 415).
builder.Services.AddRequestDecompression(options =>
{
    options.DecompressionProviders.Remove("br");
    options.DecompressionProviders.Remove("deflate");
});
// Ready: RabbitMQ (added by AddRabbitMq) and the app registry's MongoDB.
builder.Services.AddHealthChecks().Add(new HealthCheckRegistration("mongo",
    sp => new MongoHealthCheck(() => sp.GetRequiredService<RegisteredAppStore>().Database), null, null));

// Behind nginx. X-Forwarded-* is honoured only from trusted proxies (own Docker network + TRUSTED_PROXIES),
// so client IP (rate limits) and scheme cannot be faked by a client.
builder.Services.AddTrustedForwardedHeaders(builder.Configuration);

var app = builder.Build();

app.UseForwardedHeaders();
// Ingest order: key check (401, body unread) → per-key rate limit (429) → gzip → 10 MB limit (413) → JSON.
app.UseMiddleware<IngestKeyMiddleware>();
app.UseRateLimiter();
app.UseRequestDecompression();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.MapLogsEndpoints();
app.MapOtlpEndpoints();
app.MapMetriqueeHealth();
app.MapPlatformMetrics();

app.Run();
return 0;

// Visible to the integration tests (WebApplicationFactory<Program>).
public partial class Program;
