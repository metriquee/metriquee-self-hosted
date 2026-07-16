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
        var mongo = configuration.GetSection("Mongo");
        var connectionString = mongo["ConnectionString"]
                               ?? throw new InvalidOperationException(
                                   "Missing 'Mongo:ConnectionString' required by the app registry.");

        services.AddSingleton(new AppRegistryOptions
        {
            ConnectionString = connectionString,
            Database = mongo["Database"] ?? "logging"
        });
        services.AddSingleton<RegisteredAppStore>();
        services.AddHostedService<RegisteredAppRefreshService>();
        return services;
    }
}