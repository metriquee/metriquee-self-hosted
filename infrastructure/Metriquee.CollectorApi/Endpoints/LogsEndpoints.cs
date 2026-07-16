using Metriquee.CollectorApi.Auth;
using Metriquee.CollectorApi.Models;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Services;

namespace Metriquee.CollectorApi.Endpoints;

public static class LogsEndpoints
{
    public static WebApplication MapLogsEndpoints(this WebApplication app)
    {
        app.MapPost("/api/logs/console", (BatchPayload payload, ILogger<Program> logger) =>
            {
                logger.LogInformation(
                    "Received batch from {ApiKey} flushed at {FlushedAt}: " +
                    "{HttpCount} http, {ExceptionCount} exception, {MetricsCount} metrics, {HealthCount} health events",
                    payload.ApiKey,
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
                IRabbitMqPublisher publisher,
                ILogger<Program> logger) =>
            {
                logger.LogInformation(
                    "Received batch from {ApiKey} flushed at {FlushedAt}: " +
                    "{HttpCount} http, {ExceptionCount} exception, {MetricsCount} metrics, {HealthCount} health events",
                    payload.ApiKey,
                    payload.FlushedAt,
                    payload.HttpEvents.Count,
                    payload.ExceptionEvents.Count,
                    payload.MetricsEvents.Count,
                    payload.HealthEvents.Count);

                await publisher.PublishAsync(new BatchLogReceived
                {
                    ApiKey = payload.ApiKey,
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

                logger.LogInformation("Published batch from {ApiKey} to RabbitMQ", payload.ApiKey);

                return Results.Accepted();
            })
            .AddEndpointFilter<ApiKeyAuthFilter>();

        return app;
    }
}