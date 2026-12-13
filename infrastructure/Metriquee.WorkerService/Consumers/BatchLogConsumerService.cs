using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Services;
using Metriquee.Shared.Contracts;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Metriquee.WorkerService.Consumers;

public sealed class BatchLogConsumerService(
    RabbitMqConnection rabbit,
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqSettings> settings,
    ILogger<BatchLogConsumerService> logger) : BackgroundService
{
    // Tracks per-message processing attempts so a poison message is dropped after MaxRetries
    // rather than being requeued forever. In-memory: a worker restart resets counts (acceptable).
    private readonly ConcurrentDictionary<string, int> _attempts = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var maxRetries = Math.Max(1, settings.Value.MaxRetries);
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

        var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        try
        {
            await channel.ExchangeDeclareAsync(
                RabbitMqSettings.ExchangeName,
                ExchangeType.Fanout,
                true,
                false,
                cancellationToken: stoppingToken);

            await channel.QueueDeclareAsync(
                RabbitMqSettings.QueueName,
                true,
                false,
                false,
                cancellationToken: stoppingToken);

            await channel.QueueBindAsync(
                RabbitMqSettings.QueueName,
                RabbitMqSettings.ExchangeName,
                string.Empty,
                cancellationToken: stoppingToken);

            await channel.BasicQosAsync(0, 1, false, stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, ea) => HandleMessageAsync(channel, ea, maxRetries, retryDelay, stoppingToken);

            await channel.BasicConsumeAsync(
                RabbitMqSettings.QueueName,
                false,
                consumer,
                stoppingToken);

            logger.LogInformation("RabbitMQ consumer started on queue {Queue}", RabbitMqSettings.QueueName);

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
        int maxRetries,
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
            // Malformed payloads can never succeed on retry — drop immediately.
            logger.LogError(ex, "Discarding unparseable message {MessageId}", messageKey);
            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            return;
        }

        if (batch is null)
        {
            logger.LogError("Discarding null-payload message {MessageId}", messageKey);
            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<BatchLogReceivedConsumer>();
            await processor.ProcessAsync(batch, messageKey, stoppingToken);

            _attempts.TryRemove(messageKey, out _);
            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down mid-process: leave the message unacked for redelivery, don't count it.
        }
        catch (Exception ex)
        {
            var attempts = _attempts.AddOrUpdate(messageKey, 1, (_, n) => n + 1);

            if (attempts < maxRetries)
            {
                logger.LogWarning(ex,
                    "Error processing message {MessageId} (attempt {Attempt}/{Max}); requeueing",
                    messageKey, attempts, maxRetries);

                if (retryDelay > TimeSpan.Zero) await Task.Delay(retryDelay, stoppingToken);
                await channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
            }
            else
            {
                logger.LogError(ex,
                    "Dropping poison message {MessageId} after {Attempt} attempts", messageKey, attempts);

                _attempts.TryRemove(messageKey, out _);
                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            }
        }
    }
}