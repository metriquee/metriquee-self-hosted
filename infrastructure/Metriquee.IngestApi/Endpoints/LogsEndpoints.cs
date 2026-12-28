using Metriquee.IngestApi.Auth;
using Metriquee.IngestApi.Diagnostics;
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
                    "{HttpCount} http, {ExceptionCount} exception, {MetricsCount} metrics, {HealthCount} health, {LogCount} log events",
                    IngestKeyMiddleware.GetKey(http).AppId,
                    payload.FlushedAt,
                    payload.HttpEvents.Count,
                    payload.ExceptionEvents.Count,
                    payload.MetricsEvents.Count,
                    payload.HealthEvents.Count,
                    payload.LogEvents.Count);

                return Results.Ok();
            })
            .RequireRateLimiting(IngestRateLimiting.PolicyName);

        app.MapPost("/api/logs", async (
                BatchPayload payload,
                HttpContext http,
                IRabbitMqPublisher publisher,
                IngestStats stats,
                ILogger<Program> logger) =>
            {
                // The app is identified only by the key the middleware validated, never by the body.
                var key = IngestKeyMiddleware.GetKey(http);
                var appId = key.AppId;

                logger.LogDebug(
                    "Received batch from app {AppId} flushed at {FlushedAt}: " +
                    "{HttpCount} http, {ExceptionCount} exception, {MetricsCount} metrics, {HealthCount} health, {LogCount} log events",
                    appId,
                    payload.FlushedAt,
                    payload.HttpEvents.Count,
                    payload.ExceptionEvents.Count,
                    payload.MetricsEvents.Count,
                    payload.HealthEvents.Count,
                    payload.LogEvents.Count);

                var batch = new BatchLogReceived
                {
                    AppId = key.AppId,
                    KeyId = key.KeyId,
                    FlushedAt = payload.FlushedAt,
                    ReceivedAt = DateTimeOffset.UtcNow,
                    Environment = payload.Environment,
                    Release = payload.Release,
                    Host = payload.Host,
                    BatchId = payload.BatchId,
                    DroppedEvents = payload.DroppedEvents is > 0 ? payload.DroppedEvents : null,
                    Sdk = payload.Sdk,
                    HttpEvents = payload.HttpEvents,
                    ExceptionEvents = payload.ExceptionEvents,
                    MetricsEvents = payload.MetricsEvents,
                    HealthEvents = payload.HealthEvents,
                    LogEvents = payload.LogEvents
                };
                try
                {
                    await publisher.PublishAsync(batch, http.RequestAborted);
                }
                catch (BrokerUnavailableException ex)
                {
                    // Nothing was accepted: the SDK keeps the batch and retries after Retry-After.
                    stats.BrokerUnavailable();
                    logger.LogWarning("Batch from app {AppId} not accepted: {Reason}", appId, ex.Message);
                    return BrokerUnavailable(http);
                }

                stats.Accepted(batch);

                logger.LogDebug("Published batch from app {AppId} to RabbitMQ", appId);

                return Results.Accepted();
            })
            .RequireRateLimiting(IngestRateLimiting.PolicyName);

        // The app's settings the SDK applies at runtime (now the log-level rules). The SDK reads this at
        // start and every 60 s with If-None-Match, so an unchanged config is a bodyless 304. Served from the
        // registry snapshot, which the app-registry event refreshes when the dashboard changes a rule.
        app.MapGet("/api/logs/config", (HttpContext http, RegisteredAppStore registry) =>
        {
            var registered = registry.ByAppId(IngestKeyMiddleware.GetKey(http).AppId);
            if (registered is null) return Results.Unauthorized();

            var etag = $"\"v{registered.LogLevelsVersion}\"";
            http.Response.Headers.ETag = etag;
            http.Response.Headers.CacheControl = "no-cache";
            if (http.Request.Headers.IfNoneMatch.Contains(etag)) return Results.StatusCode(StatusCodes.Status304NotModified);

            return Results.Ok(new
            {
                version = registered.LogLevelsVersion,
                logLevels = registered.EffectiveLogLevels.Select(r => new { category = r.Category, level = r.Level })
            });
        });

        return app;
    }

    /// <summary>Seconds a client should wait before resending when the broker cannot take a batch.</summary>
    public const int RetryAfterSeconds = 5;

    private static IResult BrokerUnavailable(HttpContext http)
    {
        http.Response.Headers.RetryAfter = RetryAfterSeconds.ToString();
        return Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Ingest is temporarily unavailable",
            detail: "The message broker cannot take the batch right now. Retry after a few seconds.");
    }
}
