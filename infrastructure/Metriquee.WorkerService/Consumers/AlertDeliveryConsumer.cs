using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Metriquee.Shared.Alerting;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Services;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Metriquee.WorkerService.Consumers;

/// <summary>
///     Drains the durable <c>alerts</c> queue and delivers each <see cref="AlertTriggered" /> to the rule's
///     channels via <see cref="NotificationDispatcher" />, then records the per-channel outcome in
///     <c>alert_history</c>. Cooldown/dedupe is already applied by the publisher (see <c>AlertSink</c>), so
///     this side is a pure fan-out. Provider failures are recorded (not requeued — a bad webhook would loop
///     forever); only unexpected errors (e.g. Mongo down) are retried with the same poison-drop policy as the
///     batch consumer.
/// </summary>
public sealed class AlertDeliveryConsumer(
    RabbitMqConnection rabbit,
    AlertChannelStore channelStore,
    AlertHistoryStore historyStore,
    NotificationDispatcher dispatcher,
    IOptions<RabbitMqSettings> settings,
    ILogger<AlertDeliveryConsumer> logger) : BackgroundService
{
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
                RabbitMqSettings.AlertsExchangeName, ExchangeType.Fanout, true, false,
                cancellationToken: stoppingToken);

            await channel.QueueDeclareAsync(
                RabbitMqSettings.AlertsQueueName, true, false, false, cancellationToken: stoppingToken);

            await channel.QueueBindAsync(
                RabbitMqSettings.AlertsQueueName, RabbitMqSettings.AlertsExchangeName, string.Empty,
                cancellationToken: stoppingToken);

            await channel.BasicQosAsync(0, 1, false, stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, ea) => HandleMessageAsync(channel, ea, maxRetries, retryDelay, stoppingToken);

            await channel.BasicConsumeAsync(RabbitMqSettings.AlertsQueueName, false, consumer, stoppingToken);
            logger.LogInformation("Alert delivery consumer started on queue {Queue}", RabbitMqSettings.AlertsQueueName);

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
        IChannel channel, BasicDeliverEventArgs ea, int maxRetries, TimeSpan retryDelay, CancellationToken stoppingToken)
    {
        var body = ea.Body.ToArray();
        var messageKey = string.IsNullOrEmpty(ea.BasicProperties.MessageId)
            ? Convert.ToHexString(SHA256.HashData(body))
            : ea.BasicProperties.MessageId!;

        AlertTriggered? alert;
        try
        {
            alert = JsonSerializer.Deserialize<AlertTriggered>(Encoding.UTF8.GetString(body));
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            logger.LogError(ex, "Discarding unparseable alert {MessageId}", messageKey);
            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            return;
        }

        if (alert is null)
        {
            logger.LogError("Discarding null-payload alert {MessageId}", messageKey);
            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            return;
        }

        try
        {
            await DeliverAsync(alert, stoppingToken);
            _attempts.TryRemove(messageKey, out _);
            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down mid-delivery: leave unacked for redelivery.
        }
        catch (Exception ex)
        {
            var attempts = _attempts.AddOrUpdate(messageKey, 1, (_, n) => n + 1);
            if (attempts < maxRetries)
            {
                logger.LogWarning(ex, "Error delivering alert {MessageId} (attempt {Attempt}/{Max}); requeueing",
                    messageKey, attempts, maxRetries);
                if (retryDelay > TimeSpan.Zero) await Task.Delay(retryDelay, stoppingToken);
                await channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
            }
            else
            {
                logger.LogError(ex, "Dropping poison alert {MessageId} after {Attempt} attempts", messageKey, attempts);
                _attempts.TryRemove(messageKey, out _);
                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            }
        }
    }

    private async Task DeliverAsync(AlertTriggered alert, CancellationToken ct)
    {
        var channels = (await channelStore.GetManyAsync(alert.ChannelIds, ct))
            .Where(c => c.Enabled)
            .ToList();

        var notification = new AlertNotification(
            RuleName: alert.IsRecovery ? $"{alert.RuleName} (recovered)" : alert.RuleName,
            Severity: AlertSeverities.Parse(alert.Severity),
            Summary: alert.Summary,
            AppId: alert.AppId,
            AppName: alert.AppName,
            Environment: alert.Environment,
            Condition: alert.ConditionType,
            Observed: alert.Observed,
            DeepLink: alert.DeepLink,
            Timestamp: alert.FiredAt);

        var deliveries = new List<AlertDeliveryRecord>(channels.Count);
        foreach (var ch in channels)
        {
            var result = await dispatcher.SendAsync(ch, notification, ct);
            deliveries.Add(new AlertDeliveryRecord
            {
                ChannelId = ch.Id,
                ChannelName = ch.Name,
                Type = ch.Type,
                Success = result.Success,
                Error = result.Error
            });
        }

        await historyStore.AddAsync(new AlertHistoryDocument
        {
            RuleId = alert.RuleId,
            RuleName = alert.RuleName,
            AppId = alert.AppId,
            ConditionType = alert.ConditionType,
            Severity = alert.Severity,
            Summary = alert.Summary,
            Observed = alert.Observed,
            Environment = alert.Environment,
            IsRecovery = alert.IsRecovery,
            FiredAt = alert.FiredAt.UtcDateTime,
            Deliveries = deliveries
        }, ct);

        if (channels.Count == 0)
            logger.LogInformation("Alert '{Summary}' fired but its rule has no enabled channels", alert.Summary);
    }
}
