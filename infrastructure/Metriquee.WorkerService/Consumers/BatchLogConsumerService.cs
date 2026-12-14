using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Services;
using Metriquee.WorkerService.Configuration;
using Metriquee.WorkerService.Diagnostics;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Metriquee.WorkerService.Consumers;

/// <summary>
///     Drains the <c>batch-logs</c> quorum queue, <see cref="WorkerSettings.Concurrency" /> batches at a time
///     (the prefetch is the same, so a busy instance leaves the rest of the queue to other instances). A batch that fails is returned to the queue after a short
///     delay; the broker counts deliveries and moves it to <c>batch-logs.dlq</c> after
///     <see cref="RabbitMqSettings.DeliveryLimit" /> attempts. A message that cannot be parsed goes there at once.
/// </summary>
public sealed class BatchLogConsumerService(
    RabbitMqConnection rabbit,
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqSettings> settings,
    IOptions<WorkerSettings> workerSettings,
    WorkerStats stats,
    ILogger<BatchLogConsumerService> logger) : BackgroundService, IConsumerState
{
    private IChannel? _channel;

    /// <summary>True while the consumer's channel is open and consuming.</summary>
    public bool IsConsuming => _channel is { IsOpen: true };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retryDelay = TimeSpan.FromMilliseconds(Math.Max(0, settings.Value.RetryDelayMs));

        IConnection connection;
        try
        {
            // The broker may not be up yet; the connection is retried in the background.
            connection = await rabbit.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var concurrency = (ushort)workerSettings.Value.EffectiveConcurrency;
        // The channel hands deliveries to up to `concurrency` handlers at once; acks from them are thread-safe.
        var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(false, false, consumerDispatchConcurrency: concurrency), stoppingToken);
        try
        {
            await RabbitMqTopology.DeclareAsync(channel, RabbitMqSettings.ExchangeName, stoppingToken);
            await RabbitMqTopology.MigrateLegacyQueueAsync(connection, RabbitMqTopology.BatchLogs, logger,
                stoppingToken);

            await channel.BasicQosAsync(0, concurrency, false, stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, ea) => HandleMessageAsync(channel, ea, retryDelay, stoppingToken);

            await channel.BasicConsumeAsync(
                RabbitMqSettings.QueueName,
                false,
                consumer,
                stoppingToken);

            _channel = channel;
            logger.LogInformation("RabbitMQ consumer started on queue {Queue}, {Concurrency} batch(es) at a time",
                RabbitMqSettings.QueueName, concurrency);

            // Keep the service alive until cancellation
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        finally
        {
            await channel.DisposeAsync();
        }
    }

    private async Task HandleMessageAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        TimeSpan retryDelay,
        CancellationToken stoppingToken)
    {
        var body = ea.Body.ToArray();
        // Stable key across redeliveries: prefer the publisher's MessageId, fall back to a body hash.
        var messageKey = string.IsNullOrEmpty(ea.BasicProperties.MessageId)
            ? Convert.ToHexString(SHA256.HashData(body))
            : ea.BasicProperties.MessageId!;

        BatchLogReceived? batch;
        try
        {
            batch = JsonSerializer.Deserialize<BatchLogReceived>(Encoding.UTF8.GetString(body));
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            // Malformed payloads can never succeed on retry: straight to the dead-letter queue.
            logger.LogError(ex, "Dead-lettering unparseable message {MessageId}", messageKey);
            stats.Batch("dead_lettered");
            await channel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken);
            return;
        }

        if (batch is null)
        {
            logger.LogError("Dead-lettering null-payload message {MessageId}", messageKey);
            stats.Batch("dead_lettered");
            await channel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken);
            return;
        }

        try
        {
            var started = Stopwatch.GetTimestamp();
            using var scope = scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<BatchLogReceivedConsumer>();
            var stored = await processor.ProcessAsync(batch, messageKey, stoppingToken);

            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            if (stored) stats.BatchStored(batch, Stopwatch.GetElapsedTime(started));
            else stats.Batch("skipped");
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down mid-process: leave the message unacked for redelivery.
        }
        catch (Exception ex)
        {
            // The broker counts the attempts and dead-letters the message after the delivery limit.
            stats.Batch("failed");
            logger.LogWarning(ex,
                "Error processing message {MessageId} (earlier deliveries: {Deliveries}/{Limit}); returning it to the queue",
                messageKey, DeliveryCount(ea), RabbitMqSettings.DeliveryLimit);

            if (retryDelay > TimeSpan.Zero) await Task.Delay(retryDelay, stoppingToken);
            await channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
        }
    }

    /// <summary>How often the broker delivered this message before (quorum queues set <c>x-delivery-count</c>).</summary>
    internal static long DeliveryCount(BasicDeliverEventArgs ea) =>
        ea.BasicProperties.Headers?.TryGetValue("x-delivery-count", out var value) == true && value is not null
            ? Convert.ToInt64(value)
            : 0;
}
