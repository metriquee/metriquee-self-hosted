using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Hosting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     Dependency checks behind <c>/health/ready</c> (MongoDB, Elasticsearch; RabbitMQ is added by
///     <c>AddRabbitMq</c>). The endpoints are unauthenticated and not proxied by the dashboard's nginx, so
///     they are reachable only inside the Docker network.
/// </summary>
public static class SelfHealthEndpoints
{
    public static IServiceCollection AddSelfHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .Add(new HealthCheckRegistration("mongo",
                sp => new MongoHealthCheck(() => sp.GetRequiredService<IMongoDatabase>()), null, null))
            .AddCheck<ElasticsearchHealthCheck>("elasticsearch");
        return services;
    }
}
