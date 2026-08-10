using Metriquee.Shared.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Metriquee.Shared.Extensions;

public static class AppRegistryExtensions
{
    /// <summary>
    ///     Registers the shared, persisted app registry (Mongo-backed cache + periodic refresh). Reads
    ///     the Mongo connection from the standard "Mongo" config section used across the pipeline.
    /// </summary>
    public static IServiceCollection AddAppRegistry(this IServiceCollection services, IConfiguration configuration)
    {
        // Read the section inside the factory, not here: registration runs before the host is built, so
        // configuration sources added afterwards (a test host's ConfigureAppConfiguration, for one) would
        // otherwise be ignored and the registry would keep the appsettings.json connection string.
        services.AddSingleton(_ =>
        {
            var mongo = configuration.GetSection("Mongo");
            var connectionString = mongo["ConnectionString"]
                                   ?? throw new InvalidOperationException(
                                       "Missing 'Mongo:ConnectionString' required by the app registry.");

            return new AppRegistryOptions
            {
                ConnectionString = connectionString,
                Database = mongo["Database"] ?? "logging"
            };
        });
        services.AddSingleton<RegisteredAppStore>();
        services.AddHostedService<RegisteredAppRefreshService>();
        return services;
    }
}