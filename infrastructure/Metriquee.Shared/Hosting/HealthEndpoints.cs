using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Metriquee.Shared.Hosting;

/// <summary>
///     The same two health endpoints on every Metriquee service:
///     <list type="bullet">
///         <item><c>/health/live</c>: the process answers. No dependency checks; the container healthcheck
///         (<c>--healthcheck</c>) calls this, so a broker or database outage never restarts a service.</item>
///         <item><c>/health/ready</c>: every registered dependency check (RabbitMQ, MongoDB, Elasticsearch,
///         the worker's consumers). 200 when all are healthy, 503 otherwise, with one line per check. The
///         System status page reads these.</item>
///     </list>
///     Responses carry only statuses and short descriptions, never exception details.
/// </summary>
public static class HealthEndpoints
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static WebApplication MapMetriqueeHealth(this WebApplication app)
    {
        app.MapHealthChecks(LivePath, new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteAsync
        });
        app.MapHealthChecks(ReadyPath, new HealthCheckOptions { ResponseWriter = WriteAsync });
        return app;
    }

    private static Task WriteAsync(HttpContext http, HealthReport report)
    {
        http.Response.ContentType = "application/json";
        return http.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(
                e => e.Key,
                e => new { status = e.Value.Status.ToString(), description = e.Value.Description })
        }, Json));
    }
}
