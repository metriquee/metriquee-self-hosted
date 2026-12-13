using Elastic.Clients.Elasticsearch;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Metriquee.WorkerService.Diagnostics;

/// <summary>Healthy when the Elasticsearch cluster answers and is not red.</summary>
public sealed class ElasticsearchHealthCheck(ElasticsearchClient client) : IHealthCheck
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            var health = await client.Cluster.HealthAsync(timeout.Token);
            if (!health.IsValidResponse) return HealthCheckResult.Unhealthy("Elasticsearch is not reachable");

            var status = health.Status.ToString().ToLowerInvariant();
            return status == "red"
                ? HealthCheckResult.Unhealthy("cluster status red")
                : HealthCheckResult.Healthy($"cluster status {status}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Elasticsearch did not answer in time");
        }
    }
}
