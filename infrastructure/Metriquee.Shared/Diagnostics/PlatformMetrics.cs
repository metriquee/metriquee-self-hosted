using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace Metriquee.Shared.Diagnostics;

/// <summary>
///     Each service's metrics in Prometheus format at <c>/metrics</c> on the internal port 9090
///     (<c>Metrics:Port</c>), through OpenTelemetry. The port is published nowhere and nginx never proxies to it:
///     a Prometheus on the stack's Docker network scrapes <c>ingest-api:9090</c>, <c>query-api:9090</c> and the
///     workers. The same path on the service port (8080) is 404. Next to it, <c>/status</c> returns the
///     process's <see cref="ServiceStatusReport" /> (version, uptime, CPU, memory) for the System status page.
///     <para>
///         Exported meters: ASP.NET Core (request count and duration, Kestrel connections, rate limiting), the .NET
///         runtime (GC, memory, thread pool), outgoing HTTP, and the service's own meter (batches, events, write
///         times, queue depth; see <c>IngestStats</c> and <c>WorkerStats</c>).
///     </para>
/// </summary>
public static class PlatformMetrics
{
    public const string PortKey = "Metrics:Port";
    public const int DefaultPort = 9090;
    public const string Path = "/metrics";

    public static IHostApplicationBuilder AddPlatformMetrics(this IHostApplicationBuilder builder, string serviceName,
        params string[] meters)
    {
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithMetrics(metrics => metrics
                .AddMeter("Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel",
                    "Microsoft.AspNetCore.RateLimiting", "System.Runtime", "System.Net.Http")
                .AddMeter(meters)
                .AddPrometheusExporter());
        ServiceStatus.Register(builder.Services);
        return builder;
    }

    public static WebApplication MapPlatformMetrics(this WebApplication app)
    {
        var port = app.Configuration.GetValue(PortKey, DefaultPort);
        app.MapPrometheusScrapingEndpoint(Path).RequireHost($"*:{port}");
        app.MapGet(ServiceStatus.Path, (HttpContext http) => Results.Ok(ServiceStatus.Build(http.RequestServices)))
            .RequireHost($"*:{port}").ExcludeFromDescription();
        return app;
    }
}
