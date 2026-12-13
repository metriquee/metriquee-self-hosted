using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Metriquee.WorkerService.Diagnostics;

/// <summary>A queue consumer that reports whether it is consuming.</summary>
public interface IConsumerState
{
    bool IsConsuming { get; }
}

/// <summary>Healthy while the given consumer's channel is open and consuming.</summary>
public sealed class ConsumerHealthCheck<TConsumer>(TConsumer consumer) : IHealthCheck
    where TConsumer : IConsumerState
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        return Task.FromResult(consumer.IsConsuming
            ? HealthCheckResult.Healthy("consuming")
            : HealthCheckResult.Unhealthy("not consuming"));
    }
}

/// <summary>Degraded once Elasticsearch has rejected search documents for good since the worker started.</summary>
public sealed class SearchRejectionsHealthCheck(WorkerStats stats) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var rejected = stats.SearchRejectedTotal;
        return Task.FromResult(rejected == 0
            ? HealthCheckResult.Healthy("none")
            : HealthCheckResult.Degraded($"{rejected} search document(s) rejected since start"));
    }
}
