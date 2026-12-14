using Metriquee.Shared.Services;

namespace Metriquee.WorkerService.Diagnostics;

/// <summary>
///     Reads how many messages wait in each work queue and dead-letter queue every 15 s, for the
///     <c>metriquee.worker.queue.messages</c> gauge. A growing work queue means the workers fall behind ingest.
/// </summary>
public sealed class QueueDepthSampler(RabbitMqConnection rabbit, WorkerStats stats, ILogger<QueueDepthSampler> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            if (rabbit is not { IsConnected: true, Current: { } connection }) continue;
            try
            {
                foreach (var work in RabbitMqTopology.WorkQueues)
                foreach (var queue in new[] { work.Queue, work.DeadLetterQueue })
                    stats.QueueMessages(queue, await RabbitMqTopology.MessageCountAsync(connection, queue, stoppingToken));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Could not read the queue depths");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
