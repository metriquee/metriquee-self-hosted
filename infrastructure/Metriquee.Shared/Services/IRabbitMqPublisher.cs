namespace Metriquee.Shared.Services;

public interface IRabbitMqPublisher
{
    /// <summary>Publishes a telemetry batch to the batch-log-received exchange.</summary>
    Task PublishAsync<T>(T message, CancellationToken ct = default);

    /// <summary>Publishes a message to the named durable fanout exchange (declared on first use).</summary>
    Task PublishToAsync<T>(string exchange, T message, CancellationToken ct = default);
}