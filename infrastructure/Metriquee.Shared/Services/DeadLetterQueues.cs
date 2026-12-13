using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Metriquee.Shared.Services;

/// <summary>One dead-letter queue as the dashboard shows it.</summary>
public sealed record DeadLetterQueueInfo(string Queue, string Source, long Messages);

/// <summary>
///     Reads how many messages wait in each dead-letter queue and sends them back for processing. Messages
///     land there after <c>RabbitMqSettings.DeliveryLimit</c> failed attempts (or when unparseable); once the
///     cause is fixed (Elasticsearch back, a bug fixed) an operator requeues them.
/// </summary>
public sealed class DeadLetterQueues(RabbitMqConnection rabbit, ILogger<DeadLetterQueues> logger)
{
    public async Task<IReadOnlyList<DeadLetterQueueInfo>> ListAsync(CancellationToken ct)
    {
        var connection = Connected();
        var result = new List<DeadLetterQueueInfo>();
        foreach (var work in RabbitMqTopology.WorkQueues)
            result.Add(new DeadLetterQueueInfo(work.DeadLetterQueue, work.Queue,
                await CountAsync(connection, work.DeadLetterQueue, ct)));
        return result;
    }

    /// <summary>
    ///     Moves the messages now in <paramref name="deadLetterQueue" /> back to their work queue. Only the
    ///     messages present at the start are moved, so one that fails again cannot loop. Null when the queue is
    ///     not a known dead-letter queue.
    /// </summary>
    public async Task<int?> RequeueAsync(string deadLetterQueue, CancellationToken ct)
    {
        if (RabbitMqTopology.ForDeadLetterQueue(deadLetterQueue) is not { } work) return null;

        var connection = Connected();
        var waiting = await CountAsync(connection, deadLetterQueue, ct);
        if (waiting == 0) return 0;

        var moved = await RabbitMqTopology.MoveAsync(connection, deadLetterQueue, work.Exchange, null, ct,
            (int)Math.Min(waiting, int.MaxValue));
        logger.LogInformation("Requeued {Count} message(s) from {DeadLetterQueue} to {Queue}",
            moved, deadLetterQueue, work.Queue);
        return moved;
    }

    private IConnection Connected() =>
        rabbit is { IsConnected: true, Current: { } connection }
            ? connection
            : throw new BrokerUnavailableException("Not connected to RabbitMQ.");

    private static async Task<long> CountAsync(IConnection connection, string queue, CancellationToken ct)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        try
        {
            return (await channel.QueueDeclarePassiveAsync(queue, ct)).MessageCount;
        }
        catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 404)
        {
            return 0; // Not declared yet: the worker has not run, so nothing was dead-lettered.
        }
    }
}
