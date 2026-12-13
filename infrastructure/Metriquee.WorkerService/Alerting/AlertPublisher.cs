using System.Text;
using System.Text.Json;
using Metriquee.Shared.Alerting;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Services;
using RabbitMQ.Client;

namespace Metriquee.WorkerService.Alerting;

public interface IAlertPublisher
{
    Task PublishAsync(AlertTriggered message, CancellationToken ct = default);
}

/// <summary>
///     Publishes <see cref="AlertTriggered" /> to the durable <c>alerts</c> fanout exchange. Mirrors
///     <c>RabbitMqPublisher</c>: one channel guarded by a semaphore (RabbitMQ 7.x channels are not
///     concurrency-safe). The detector and the evaluator publish here; <c>AlertDeliveryConsumer</c> drains.
/// </summary>
public sealed class AlertPublisher(RabbitMqConnection rabbit) : IAlertPublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChannel? _channel;

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
        _gate.Dispose();
    }

    public async Task PublishAsync(AlertTriggered message, CancellationToken ct = default)
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));

        var properties = new BasicProperties
        {
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            MessageId = Guid.NewGuid().ToString("N")
        };

        await _gate.WaitAsync(ct);
        try
        {
            var channel = await EnsureChannelAsync(ct);
            await channel.BasicPublishAsync(
                RabbitMqSettings.AlertsExchangeName, string.Empty, false, properties, body, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    // Caller must hold _gate.
    private async Task<IChannel> EnsureChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true }) return _channel;

        if (rabbit is not { IsConnected: true, Current: { } connection })
            throw new BrokerUnavailableException("Not connected to RabbitMQ.");

        _channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await _channel.ExchangeDeclareAsync(
            RabbitMqSettings.AlertsExchangeName, ExchangeType.Fanout, true, false, cancellationToken: ct);

        return _channel;
    }
}
