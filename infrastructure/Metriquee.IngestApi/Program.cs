using Metriquee.IngestApi;
using Metriquee.IngestApi.Auth;
using Metriquee.IngestApi.Endpoints;
using Metriquee.Shared.Extensions;
using Metriquee.Shared.Hosting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

if (HealthcheckCommand.TryRun(args, "/health/live") is { } healthcheckExitCode) return healthcheckExitCode;

var builder = WebApplication.CreateBuilder(args);

// One ingest request may carry at most 10 MB (the SDK splits batches well below this; nginx in front
// enforces the same limit). Larger bodies are rejected with 413 before they are read.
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
builder.Services.AddHealthChecks();

// Behind nginx. X-Forwarded-* is honoured only from trusted proxies (own Docker network + TRUSTED_PROXIES),
// so client IP (rate limits) and scheme cannot be faked by a client.
builder.Services.AddTrustedForwardedHeaders(builder.Configuration);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseRateLimiter();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.MapLogsEndpoints();
// Live: the process answers (the container healthcheck). Ready: it can take batches (RabbitMQ connected).
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains(RabbitMqExtensions.ReadyTag) });

app.Run();
return 0;
