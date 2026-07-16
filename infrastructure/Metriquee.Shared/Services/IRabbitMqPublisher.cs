namespace Metriquee.Shared.Services;

public interface IRabbitMqPublisher
{
    Task PublishAsync<T>(T message, CancellationToken ct = default);
}