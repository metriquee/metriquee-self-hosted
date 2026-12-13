using Metriquee.Shared.Alerting;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Services;

namespace Metriquee.WorkerService.Alerting;

public interface IAlertPublisher
{
    Task PublishAsync(AlertTriggered message, CancellationToken ct = default);
}

/// <summary>
///     Publishes <see cref="AlertTriggered" /> to the durable <c>alerts</c> fanout exchange through the shared
///     confirming publisher: a call returns only once the broker has stored the alert. The detector and the
///     evaluator publish here; <c>AlertDeliveryConsumer</c> drains.
/// </summary>
public sealed class AlertPublisher(IRabbitMqPublisher publisher) : IAlertPublisher
{
    public Task PublishAsync(AlertTriggered message, CancellationToken ct = default)
    {
        return publisher.PublishToAsync(RabbitMqSettings.AlertsExchangeName, message, ct);
    }
}
