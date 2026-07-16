using Metriquee.Shared.Configuration;
using Metriquee.Shared.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;

namespace Metriquee.Shared.Extensions;

public static class RabbitMqExtensions
{
    private const int MaxRetries = 10;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddRabbitMq(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var section = configuration.GetSection(RabbitMqSettings.SectionName);
        services.Configure<RabbitMqSettings>(section);

        var settings = section.Get<RabbitMqSettings>()!;

        services.AddSingleton<IConnection>(_ =>
            CreateConnectionAsync(settings).GetAwaiter().GetResult());

        services.AddSingleton<IRabbitMqPublisher, RabbitMqPublisher>();

        return services;
    }

    private static async Task<IConnection> CreateConnectionAsync(RabbitMqSettings settings)
    {
        var factory = new ConnectionFactory
        {
            HostName = settings.Host,
            UserName = settings.Username,
            Password = settings.Password,
            VirtualHost = settings.VirtualHost,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };

        for (var attempt = 1; attempt <= MaxRetries; attempt++)
            try
            {
                return await factory.CreateConnectionAsync();
            }
            catch when (attempt < MaxRetries)
            {
                await Task.Delay(RetryDelay);
            }

        throw new InvalidOperationException(
            $"Unable to connect to RabbitMQ at {settings.Host} after {MaxRetries} attempts");
    }
}