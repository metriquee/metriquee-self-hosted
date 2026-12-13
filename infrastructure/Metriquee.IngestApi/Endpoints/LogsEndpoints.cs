using Metriquee.IngestApi.Auth;
using Metriquee.IngestApi.Models;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Services;

namespace Metriquee.IngestApi.Endpoints;

public static class LogsEndpoints
{
    public static WebApplication MapLogsEndpoints(this WebApplication app)
    {
        app.MapPost("/api/logs/console", (BatchPayload payload, HttpContext http, ILogger<Program> logger) =>
            {
                logger.LogInformation(
                    "Received batch from app {AppId} flushed at {FlushedAt}: " +
                    "{HttpCount} http, {ExceptionCount} exception, {MetricsCount} metrics, {HealthCount} health events",
                    AppId.Compute(ApiKeyAuthFilter.GetApiKey(http)),
                    payload.FlushedAt,
                    payload.HttpEvents.Count,
                    payload.ExceptionEvents.Count,
                    payload.MetricsEvents.Count,
                    payload.HealthEvents.Count);

                return Results.Ok();
            })
            .AddEndpointFilter<ApiKeyAuthFilter>();

        app.MapPost("/api/logs", async (
                BatchPayload payload,
                HttpContext http,
                IRabbitMqPublisher publisher,
                ILogger<Program> logger) =>
            {
                // The app is identified only by the key the filter validated, never by the body.
                // Logs carry the non-secret appId, never the key itself.
                var apiKey = ApiKeyAuthFilter.GetApiKey(http);
                var appId = AppId.Compute(apiKey);

                logger.LogInformation(
                    "Received batch from app {AppId} flushed at {FlushedAt}: " +
                    "{HttpCount} http, {ExceptionCount} exception, {MetricsCount} metrics, {HealthCount} health events",
                    appId,
                    payload.FlushedAt,
                    payload.HttpEvents.Count,
                    payload.ExceptionEvents.Count,
                    payload.MetricsEvents.Count,
                    payload.HealthEvents.Count);

                await publisher.PublishAsync(new BatchLogReceived
                {
                    ApiKey = apiKey,
                    FlushedAt = payload.FlushedAt,
                    ReceivedAt = DateTimeOffset.UtcNow,
                    Environment = payload.Environment,
                    Release = payload.Release,
                    Host = payload.Host,
                    HttpEvents = payload.HttpEvents,
                    ExceptionEvents = payload.ExceptionEvents,
                    MetricsEvents = payload.MetricsEvents,
                    HealthEvents = payload.HealthEvents
                });

                logger.LogInformation("Published batch from app {AppId} to RabbitMQ", appId);

                return Results.Accepted();
            })
            .AddEndpointFilter<ApiKeyAuthFilter>();

        return app;
    }
}
