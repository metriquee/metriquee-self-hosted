using Metriquee.Shared.Configuration;
using Metriquee.Shared.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Metriquee.Shared.Apps;

/// <summary>
///     Keeps this process's <see cref="RegisteredAppStore" /> cache current: the query API publishes
///     <see cref="Contracts.AppRegistryChanged" /> to the <c>app-registry</c> fanout exchange whenever an
///     app or ingest key is created or removed, and every listening process reloads its cache at once.
///     Each process binds its own server-named, exclusive, auto-delete queue, so every replica receives
///     every event. The cache is also reloaded after a broker reconnect (events sent while disconnected
///     are lost); <see cref="RegisteredAppRefreshService" /> remains as a 5-minute fallback.
/// </summary>
public sealed class AppRegistryChangeListener(
    RabbitMqConnection rabbit,
    RegisteredAppStore store,
    ILogger<AppRegistryChangeListener> logger) : BackgroundService
{
    private const int RefreshAttempts = 3;
    private static readonly TimeSpan RefreshRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SetupRetryDelay = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IConnection connection;
        try
        {
            // The broker may not be up yet; the connection is retried in the background. Until then the
            // cache loaded at startup and the periodic reload keep keys current.
            connection = await rabbit.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        connection.RecoverySucceededAsync += async (_, _) =>
        {
            logger.LogInformation("RabbitMQ connection recovered; reloading app registry cache");
            await RefreshAsync("broker reconnect", stoppingToken);
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            IChannel? channel = null;
            try
            {
                channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await channel.ExchangeDeclareAsync(
                    RabbitMqSettings.AppRegistryExchangeName,
                    ExchangeType.Fanout,
                    true,
                    false,
                    cancellationToken: stoppingToken);

                // Server-named, exclusive, auto-delete: one private queue per process.
                var queue = await channel.QueueDeclareAsync(
                    string.Empty,
                    false,
                    true,
                    true,
                    cancellationToken: stoppingToken);

                await channel.QueueBindAsync(
                    queue.QueueName,
                    RabbitMqSettings.AppRegistryExchangeName,
                    string.Empty,
                    cancellationToken: stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, _) => RefreshAsync("app-registry event", stoppingToken);

                // Auto-ack: a message only means "reload now"; a failed reload is retried here and,
                // failing that, covered by the periodic fallback reload.
                await channel.BasicConsumeAsync(queue.QueueName, true, consumer, stoppingToken);

                // Anything that changed between the startup load and the bind above is picked up here.
                await RefreshAsync("listener started", stoppingToken);
                logger.LogInformation("Listening for app registry changes on {Exchange}",
                    RabbitMqSettings.AppRegistryExchangeName);

                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not subscribe to app registry changes; retrying");
                try
                {
                    await Task.Delay(SetupRetryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            finally
            {
                if (channel is not null) await channel.DisposeAsync();
            }
        }
    }

    private async Task RefreshAsync(string reason, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= RefreshAttempts; attempt++)
            try
            {
                await store.RefreshAsync(ct);
                logger.LogDebug("App registry cache reloaded ({Reason})", reason);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (attempt < RefreshAttempts)
            {
                logger.LogWarning(ex, "App registry reload failed ({Reason}), attempt {Attempt}", reason, attempt);
                await Task.Delay(RefreshRetryDelay, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "App registry reload failed ({Reason}); the periodic reload will retry",
                    reason);
            }
    }
}
