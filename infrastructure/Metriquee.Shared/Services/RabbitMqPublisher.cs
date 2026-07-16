using System.Text;
using System.Text.Json;
using RabbitMQ.Client;

namespace Metriquee.Shared.Services;

public sealed class RabbitMqPublisher(IConnection connection) : IRabbitMqPublisher, IAsyncDisposable
{
    private const string ExchangeName = "batch-log-received";

    // RabbitMQ.Client 7.x channels are not safe for concurrent use. The publisher owns a single
    // channel and serializes access to it with this semaphore. (A channel pool is the scale path.)
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChannel? _channel;

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
        _gate.Dispose();
    }

    public async Task PublishAsync<T>(T message, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(message);
        var body = Encoding.UTF8.GetBytes(json);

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
                ExchangeName,
                string.Empty,
                false,
                properties,
                body,
                ct);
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

        _channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await _channel.ExchangeDeclareAsync(
            ExchangeName,
            ExchangeType.Fanout,
            true,
            false,
            cancellationToken: ct);

        return _channel;
    }
}