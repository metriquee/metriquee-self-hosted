using Metriquee.Shared.Configuration;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Services;

namespace Metriquee.QueryApi.Apps;

/// <summary>
///     Announces app and ingest-key changes on the <c>app-registry</c> exchange so the ingest API and the
///     worker reload their key cache at once. Best effort: the change is already saved in Mongo when this
///     runs, so a failed publish is logged and the receivers' 5-minute fallback reload picks it up.
/// </summary>
public sealed class AppRegistryEvents(IServiceProvider services, ILogger<AppRegistryEvents> logger)
{
    public async Task PublishAsync(string appId, string change, CancellationToken ct)
    {
        try
        {
            // Resolved here, not in the constructor: a RabbitMQ outage must not fail the request that
            // already saved the change.
            var publisher = services.GetRequiredService<IRabbitMqPublisher>();
            await publisher.PublishToAsync(RabbitMqSettings.AppRegistryExchangeName, new AppRegistryChanged
            {
                AppId = appId,
                Change = change,
                ChangedAt = DateTimeOffset.UtcNow
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex,
                "Could not announce {Change} for app {AppId}; ingest picks it up on its next periodic reload",
                change, appId);
        }
    }
}
