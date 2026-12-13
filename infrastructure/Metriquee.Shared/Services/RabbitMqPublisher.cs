using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Metriquee.Shared.Configuration;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Metriquee.Shared.Services;

/// <summary>
///     Publishes JSON messages with publisher confirms: <see cref="PublishToAsync{T}" /> returns only after the
///     broker has stored the (persistent) message in its durable queue. A nack, an unroutable message, no
///     confirm within <see cref="ConfirmTimeout" /> or a missing connection throws
///     <see cref="BrokerUnavailableException" />, so a caller never reports success for a message the broker
///     did not take.
///     <para>
///         RabbitMQ.Client 7.x channels must not be shared between concurrent callers, so each publish rents a
///         channel from a small pool (at most <see cref="MaxChannels" />, created on demand) and returns it
///         afterwards. A channel that failed is disposed rather than returned.
///     </para>
/// </summary>
public sealed class RabbitMqPublisher(RabbitMqConnection rabbit) : IRabbitMqPublisher, IAsyncDisposable
{
    public const int MaxChannels = 8;
    public static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(5);

    private static readonly CreateChannelOptions ConfirmedChannel = new(
        publisherConfirmationsEnabled: true,
        publisherConfirmationTrackingEnabled: true);

    private readonly ConcurrentDictionary<IChannel, HashSet<string>> _declared = new();
    private readonly ConcurrentBag<IChannel> _idle = [];
    private readonly SemaphoreSlim _slots = new(MaxChannels, MaxChannels);

    public async ValueTask DisposeAsync()
    {
        while (_idle.TryTake(out var channel)) await channel.DisposeAsync();
        _slots.Dispose();
    }

    public Task PublishAsync<T>(T message, CancellationToken ct = default)
    {
        return PublishToAsync(RabbitMqSettings.ExchangeName, message, ct);
    }

    public async Task PublishToAsync<T>(string exchange, T message, CancellationToken ct = default)
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            MessageId = Guid.NewGuid().ToString("N")
        };
        // Broadcast exchanges (app-registry) may have no listener at all; that is not a failure.
        var mandatory = RabbitMqTopology.WorkQueueFor(exchange) is not null;

        await _slots.WaitAsync(ct);
        IChannel? channel = null;
        try
        {
            channel = await RentAsync(ct);
            await EnsureDeclaredAsync(channel, exchange, ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ConfirmTimeout);
            await channel.BasicPublishAsync(exchange, string.Empty, mandatory, properties, body, timeout.Token);

            _idle.Add(channel);
            channel = null;
        }
        catch (PublishException ex)
        {
            throw new BrokerUnavailableException(
                ex.IsReturn ? $"No queue is bound to '{exchange}'." : "RabbitMQ did not accept the message.", ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new BrokerUnavailableException("RabbitMQ did not confirm the message in time.", ex);
        }
        catch (Exception ex) when (ex is AlreadyClosedException or OperationInterruptedException
                                       or BrokerUnreachableException)
        {
            throw new BrokerUnavailableException("The RabbitMQ connection is not available.", ex);
        }
        finally
        {
            if (channel is not null)
            {
                _declared.TryRemove(channel, out _);
                await channel.DisposeAsync();
            }

            _slots.Release();
        }
    }

    private async Task<IChannel> RentAsync(CancellationToken ct)
    {
        while (_idle.TryTake(out var idle))
        {
            if (idle.IsOpen) return idle;
            _declared.TryRemove(idle, out _);
            await idle.DisposeAsync();
        }

        if (rabbit is not { IsConnected: true, Current: { } connection })
            throw new BrokerUnavailableException("Not connected to RabbitMQ.");

        var channel = await connection.CreateChannelAsync(ConfirmedChannel, ct);
        _declared[channel] = new HashSet<string>(StringComparer.Ordinal);
        return channel;
    }

    private async Task EnsureDeclaredAsync(IChannel channel, string exchange, CancellationToken ct)
    {
        var declared = _declared.GetOrAdd(channel, _ => new HashSet<string>(StringComparer.Ordinal));
        if (declared.Contains(exchange)) return;

        await RabbitMqTopology.DeclareAsync(channel, exchange, ct);
        declared.Add(exchange);
    }
}
