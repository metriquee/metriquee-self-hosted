using Metriquee.Shared.Apps;
using Metriquee.Shared.Jobs;
using Metriquee.Shared.Retention;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Metriquee.Shared.Extensions;

public static class AppRegistryExtensions
{
    /// <summary>
    ///     Registers the shared, persisted app registry (Mongo-backed cache, loaded at startup, plus a
    ///     5-minute fallback reload). Reads the Mongo connection from the standard "Mongo" config section
    ///     used across the pipeline.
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
        // Instance settings and the background job queue live in the registry's database.
        services.AddSingleton(sp => new PlatformSettingsStore(sp.GetRequiredService<RegisteredAppStore>().Database));
        services.AddSingleton(sp => new JobStore(sp.GetRequiredService<RegisteredAppStore>().Database));
        services.AddSingleton(sp => new ScheduledRunStore(sp.GetRequiredService<RegisteredAppStore>().Database));
        services.AddHostedService<RegisteredAppRefreshService>();
        return services;
    }

    /// <summary>
    ///     Reloads the registry cache as soon as the query API announces an app or key change on the
    ///     <c>app-registry</c> exchange. For processes that validate ingest keys or act per app (ingest API,
    ///     worker). Requires <see cref="RabbitMqExtensions.AddRabbitMq" />.
    /// </summary>
    public static IServiceCollection AddAppRegistryChangeListener(this IServiceCollection services)
    {
        services.AddHostedService<AppRegistryChangeListener>();
        return services;
    }
}