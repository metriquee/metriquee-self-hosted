using Metriquee.Shared.Configuration;
using Metriquee.Shared.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Metriquee.Shared.Extensions;

public static class RabbitMqExtensions
{
    /// <summary>Health check tag for dependencies a service needs to do its work ("ready", not "live").</summary>
    public const string ReadyTag = "ready";

    public static IServiceCollection AddRabbitMq(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<RabbitMqSettings>(configuration.GetSection(RabbitMqSettings.SectionName));

        // Connects in the background with backoff: a broker that is down at startup does not crash the service.
        services.AddSingleton<RabbitMqConnection>();
        services.AddHostedService(sp => sp.GetRequiredService<RabbitMqConnection>());
        services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: [ReadyTag]);

        services.AddSingleton<IRabbitMqPublisher, RabbitMqPublisher>();

        return services;
    }
}
