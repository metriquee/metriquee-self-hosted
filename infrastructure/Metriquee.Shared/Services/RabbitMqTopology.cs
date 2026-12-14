using Metriquee.Shared.Configuration;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Metriquee.Shared.Services;

/// <summary>
///     The exchanges and queues Metriquee uses, declared the same way by whoever touches them first. The
///     publishers declare the work queues too: a message published before the worker ever ran is then
///     stored instead of being dropped as unroutable.
///     <para>
///         Work queues are quorum queues (replicated, durable). The broker counts deliveries: after
///         <see cref="RabbitMqSettings.DeliveryLimit" /> failed attempts, or when the worker rejects a message
///         it cannot parse, the message moves to the queue's dead-letter queue, where an operator can see the
///         count and send the messages back for processing.
///     </para>
/// </summary>
public static class RabbitMqTopology
{
    /// <summary>A work queue: the exchange that feeds it, its dead-letter queue and the classic queue it replaced.</summary>
    public sealed record WorkQueue(string Exchange, string Queue, string DeadLetterQueue, string LegacyQueue);

    public static readonly WorkQueue BatchLogs = new(RabbitMqSettings.ExchangeName, RabbitMqSettings.QueueName,
        RabbitMqSettings.DeadLetterQueueName, RabbitMqSettings.LegacyQueueName);

    public static readonly WorkQueue Alerts = new(RabbitMqSettings.AlertsExchangeName,
        RabbitMqSettings.AlertsQueueName, RabbitMqSettings.AlertsDeadLetterQueueName,
        RabbitMqSettings.LegacyAlertsQueueName);

    public static readonly IReadOnlyList<WorkQueue> WorkQueues = [BatchLogs, Alerts];

    /// <summary>The work queue fed by <paramref name="exchange" />, or null for a broadcast exchange.</summary>
    public static WorkQueue? ForExchange(string exchange) =>
        WorkQueues.FirstOrDefault(q => q.Exchange == exchange);

    /// <summary>The work queue whose dead-letter queue is <paramref name="deadLetterQueue" />.</summary>
    public static WorkQueue? ForDeadLetterQueue(string deadLetterQueue) =>
        WorkQueues.FirstOrDefault(q => q.DeadLetterQueue == deadLetterQueue);

    /// <summary>Messages waiting in <paramref name="queue" />; 0 when it is not declared yet.</summary>
    public static async Task<long> MessageCountAsync(IConnection connection, string queue, CancellationToken ct) =>
        (await QueueStatsAsync(connection, queue, ct)).Messages;

    /// <summary>Messages waiting in <paramref name="queue" /> and its consumers; zeros when it is not declared yet.</summary>
    public static async Task<(long Messages, long Consumers)> QueueStatsAsync(IConnection connection, string queue,
        CancellationToken ct)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        try
        {
            var ok = await channel.QueueDeclarePassiveAsync(queue, ct);
            return (ok.MessageCount, ok.ConsumerCount);
        }
        catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 404)
        {
            return (0, 0);
        }
    }

    /// <summary>Declares <paramref name="exchange" /> and, for a work exchange, its queue, binding and DLQ.</summary>
    public static async Task DeclareAsync(IChannel channel, string exchange, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, true, false, cancellationToken: ct);
        if (ForExchange(exchange) is not { } work) return;

        await channel.ExchangeDeclareAsync(RabbitMqSettings.DeadLetterExchangeName, ExchangeType.Direct, true,
            false, cancellationToken: ct);
        await channel.QueueDeclareAsync(work.DeadLetterQueue, true, false, false,
            new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: ct);
        await channel.QueueBindAsync(work.DeadLetterQueue, RabbitMqSettings.DeadLetterExchangeName,
            work.DeadLetterQueue, cancellationToken: ct);

        await channel.QueueDeclareAsync(work.Queue, true, false, false, new Dictionary<string, object?>
        {
            ["x-queue-type"] = "quorum",
            ["x-delivery-limit"] = RabbitMqSettings.DeliveryLimit,
            ["x-dead-letter-exchange"] = RabbitMqSettings.DeadLetterExchangeName,
            ["x-dead-letter-routing-key"] = work.DeadLetterQueue
        }, cancellationToken: ct);
        await channel.QueueBindAsync(work.Queue, exchange, string.Empty, cancellationToken: ct);
    }

    /// <summary>
    ///     Moves the messages still waiting in <paramref name="work" />'s old classic queue onto the new
    ///     quorum queue (through its exchange), then deletes the old queue. Does nothing when there is none.
    /// </summary>
    public static async Task MigrateLegacyQueueAsync(IConnection connection, WorkQueue work, ILogger logger,
        CancellationToken ct)
    {
        await using (var probe = await connection.CreateChannelAsync(cancellationToken: ct))
        {
            try
            {
                await probe.QueueDeclarePassiveAsync(work.LegacyQueue, ct);
            }
            catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 404)
            {
                return; // Never existed or already migrated.
            }
        }

        var moved = await MoveAsync(connection, work.LegacyQueue, work.Exchange, unbindFrom: work.Exchange, ct);
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: ct))
            await channel.QueueDeleteAsync(work.LegacyQueue, false, false, cancellationToken: ct);

        logger.LogInformation("Moved {Count} message(s) from the old queue {Old} to {New} and deleted {Old}",
            moved, work.LegacyQueue, work.Queue, work.LegacyQueue);
    }

    /// <summary>
    ///     Takes every message currently in <paramref name="sourceQueue" /> and publishes it to
    ///     <paramref name="targetExchange" /> with confirms; a message is removed from the source only after
    ///     the broker confirmed its copy. Returns how many were moved.
    /// </summary>
    public static async Task<int> MoveAsync(IConnection connection, string sourceQueue, string targetExchange,
        string? unbindFrom, CancellationToken ct, int max = int.MaxValue)
    {
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            ct);
        await DeclareAsync(channel, targetExchange, ct);

        // Stop new messages arriving in a queue that is being emptied for good.
        if (unbindFrom is not null)
            await channel.QueueUnbindAsync(sourceQueue, unbindFrom, string.Empty, cancellationToken: ct);

        var moved = 0;
        while (moved < max && await channel.BasicGetAsync(sourceQueue, false, ct) is { } message)
        {
            var properties = new BasicProperties
            {
                ContentType = message.BasicProperties.ContentType ?? "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                MessageId = message.BasicProperties.MessageId ?? Guid.NewGuid().ToString("N")
            };
            await channel.BasicPublishAsync(targetExchange, string.Empty, true, properties, message.Body, ct);
            await channel.BasicAckAsync(message.DeliveryTag, false, ct);
            moved++;
        }

        return moved;
    }
}
