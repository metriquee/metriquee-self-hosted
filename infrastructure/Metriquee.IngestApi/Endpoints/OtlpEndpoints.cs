using Metriquee.IngestApi.Auth;
using Metriquee.IngestApi.Diagnostics;
using Metriquee.IngestApi.Otlp;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Services;

namespace Metriquee.IngestApi.Endpoints;

/// <summary>
///     OTLP/HTTP trace export (<c>POST /v1/traces</c>, behind nginx <c>/ingest/v1/traces</c>), so any official
///     OpenTelemetry SDK or collector can send spans with <c>X-Api-Key</c> as an exporter header. Protobuf and
///     OTLP JSON are accepted, gzip too. Spans go through the same queue and worker as the SDK's batches.
/// </summary>
public static class OtlpEndpoints
{
    public const string TracesPath = "/v1/traces";
    private const string Protobuf = "application/x-protobuf";
    private const string Json = "application/json";

    public static WebApplication MapOtlpEndpoints(this WebApplication app)
    {
        app.MapPost(TracesPath, async (HttpContext http, IRabbitMqPublisher publisher, IngestStats stats,
                ILogger<Program> logger) =>
            {
                var key = IngestKeyMiddleware.GetKey(http);
                var mediaType = http.Request.ContentType?.Split(';')[0].Trim().ToLowerInvariant();
                if (mediaType is not (Protobuf or Json))
                    return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType,
                        title: "Unsupported Content-Type",
                        detail: $"Send OTLP traces as {Protobuf} or {Json}.");

                using var buffer = new MemoryStream();
                await http.Request.Body.CopyToAsync(buffer, http.RequestAborted);

                List<OtlpResourceSpans> resources;
                try
                {
                    var body = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
                    resources = mediaType == Protobuf
                        ? OtlpTraceDecoder.DecodeProtobuf(body)
                        : OtlpTraceDecoder.DecodeJson(body);
                }
                catch (FormatException ex)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                        title: "Invalid OTLP trace request", detail: ex.Message);
                }

                // One batch per environment / release / host, since a batch carries one set of resource tags.
                var now = DateTimeOffset.UtcNow;
                var batches = resources
                    .Where(r => r.Spans.Count > 0)
                    .GroupBy(r => (r.Environment, r.Release, r.Host))
                    .Select(g => new BatchLogReceived
                    {
                        AppId = key.AppId,
                        KeyId = key.KeyId,
                        FlushedAt = now,
                        ReceivedAt = now,
                        Environment = g.Key.Environment,
                        Release = g.Key.Release,
                        Host = g.Key.Host,
                        Spans = g.SelectMany(r => r.Spans).ToList()
                    })
                    .ToList();

                try
                {
                    foreach (var batch in batches)
                    {
                        await publisher.PublishAsync(batch, http.RequestAborted);
                        stats.Accepted(batch);
                    }
                }
                catch (BrokerUnavailableException ex)
                {
                    // OTLP exporters retry 503 after Retry-After.
                    stats.BrokerUnavailable();
                    logger.LogWarning("Spans from app {AppId} not accepted: {Reason}", key.AppId, ex.Message);
                    http.Response.Headers.RetryAfter = LogsEndpoints.RetryAfterSeconds.ToString();
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Ingest is temporarily unavailable",
                        detail: "The message broker cannot take the spans right now. Retry after a few seconds.");
                }

                // An empty ExportTraceServiceResponse means full success.
                return mediaType == Protobuf
                    ? Results.Bytes([], Protobuf)
                    : Results.Text("{}", Json);
            })
            .RequireRateLimiting(IngestRateLimiting.PolicyName);

        return app;
    }
}
