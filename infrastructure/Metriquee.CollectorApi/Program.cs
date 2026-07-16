using Metriquee.CollectorApi.Endpoints;
using Metriquee.Shared.Extensions;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddRabbitMq(builder.Configuration);
// Accept ingest keys registered at runtime (shared persisted registry, cached in-memory).
builder.Services.AddAppRegistry(builder.Configuration);
builder.Services.AddHealthChecks();

// Behind nginx (TLS terminated at the proxy). Honor X-Forwarded-* so scheme/client IP are correct.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Trust the proxy network in front of the container.
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.MapLogsEndpoints();
app.MapHealthChecks("/health/live");

app.Run();