using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.Shared.Hosting;

/// <summary>Healthy when MongoDB answers a ping within a few seconds.</summary>
public sealed class MongoHealthCheck(Func<IMongoDatabase> database) : IHealthCheck
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            await database().RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1),
                cancellationToken: timeout.Token);
            return HealthCheckResult.Healthy("reachable");
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException or OperationCanceledException
                                       && !ct.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("MongoDB is not reachable");
        }
    }
}
