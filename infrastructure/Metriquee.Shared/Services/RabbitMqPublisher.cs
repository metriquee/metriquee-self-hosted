using System.Text;
using System.Text.Json;
using RabbitMQ.Client;

namespace Metriquee.Shared.Services;

public sealed class RabbitMqPublisher(RabbitMqConnection rabbit) : IRabbitMqPublisher, IAsyncDisposable
{
    private const string ExchangeName = "batch-log-received";

    // Exchanges already declared on the current channel. Cleared whenever the channel is recreated.
    private readonly HashSet<string> _declared = new(StringComparer.Ordinal);

    // RabbitMQ.Client 7.x channels are not safe for concurrent use. The publisher owns a single
    // channel and serializes access to it with this semaphore. (A channel pool is the scale path.)
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChannel? _channel;

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
        _gate.Dispose();
    }

    public Task PublishAsync<T>(T message, CancellationToken ct = default)
    {
        return PublishToAsync(ExchangeName, message, ct);
    }

    public async Task PublishToAsync<T>(string exchange, T message, CancellationToken ct = default)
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
            var channel = await EnsureChannelAsync(exchange, ct);

            await channel.BasicPublishAsync(
                exchange,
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
    private async Task<IChannel> EnsureChannelAsync(string exchange, CancellationToken ct)
    {
        if (_channel is not { IsOpen: true })
        {
            // Fail fast while the broker is unreachable; the ingest API turns this into 503 + Retry-After.
            if (rabbit is not { IsConnected: true, Current: { } connection })
                throw new BrokerUnavailableException("Not connected to RabbitMQ.");

            _channel = await connection.CreateChannelAsync(cancellationToken: ct);
            _declared.Clear();
        }

        if (_declared.Add(exchange))
            await _channel.ExchangeDeclareAsync(
                exchange,
                ExchangeType.Fanout,
                true,
                false,
                cancellationToken: ct);

        return _channel;
    }
}
