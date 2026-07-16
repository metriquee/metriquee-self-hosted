using Metriquee.Shared.Alerting;
using Microsoft.Extensions.DependencyInjection;

namespace Metriquee.Shared.Extensions;

public static class AlertingExtensions
{
    /// <summary>
    ///     Registers the alerting domain shared by the query API (channel/rule CRUD + "send test") and the
    ///     worker (delivery, M5): the pluggable notification providers, the dispatcher that routes by channel
    ///     type, the Mongo-backed channel/rule stores, and an index initializer. Requires an
    ///     <see cref="MongoDB.Driver.IMongoDatabase" /> to already be registered (each host's <c>AddMongo</c>).
    ///     Adding a provider later = register one more <see cref="INotificationProvider" /> here.
    /// </summary>
    public static IServiceCollection AddAlerting(this IServiceCollection services)
    {
        services.AddHttpClient(AlertingDefaults.HttpClientName,
            client => client.Timeout = AlertingDefaults.HttpTimeout);

        services.AddSingleton<INotificationProvider, TelegramNotificationProvider>();
        services.AddSingleton<INotificationProvider, WebhookNotificationProvider>();
        services.AddSingleton<NotificationDispatcher>();

        services.AddSingleton<AlertChannelStore>();
        services.AddSingleton<AlertRuleStore>();
        services.AddSingleton<AlertStateStore>();
        services.AddSingleton<AlertHistoryStore>();

        services.AddHostedService<AlertIndexInitializer>();

        return services;
    }
}
