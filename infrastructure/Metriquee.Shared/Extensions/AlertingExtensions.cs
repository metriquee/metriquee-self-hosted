using Metriquee.Shared.Alerting;
using Metriquee.Shared.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Metriquee.Shared.Extensions;

public static class AlertingExtensions
{
    /// <summary>
    ///     Registers the alerting domain shared by the query API (channel/rule CRUD + "send test") and the
    ///     worker (delivery, M5): the pluggable notification providers, the dispatcher that routes by channel
    ///     type, the Mongo-backed channel/rule stores, and an index initializer. Requires an
    ///     <see cref="MongoDB.Driver.IMongoDatabase" /> to already be registered (each host's <c>AddMongo</c>).
    ///     Adding a provider later = register one more <see cref="INotificationProvider" /> here. Channel secrets
    ///     are stored encrypted, so the host refuses to start without a valid <c>Secrets:EncryptionKey</c>.
    /// </summary>
    public static IServiceCollection AddAlerting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SecretsSettings>()
            .Bind(configuration.GetSection(SecretsSettings.SectionName))
            .Validate(s => SecretProtector.TryParseKey(s.EncryptionKey, out _), SecretProtector.KeyProblem)
            .ValidateOnStart();
        services.AddSingleton<SecretProtector>();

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
