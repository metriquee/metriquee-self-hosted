using Metriquee.Shared.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Metriquee.Shared.Services;

/// <summary>
///     The process's one RabbitMQ connection, opened in the background. Startup never waits for the broker:
///     the connection is retried with backoff (1 s doubling to 30 s, with jitter) until it opens, and after
///     that the client's automatic recovery takes over. Until then <see cref="IsConnected" /> is false,
///     publishers fail fast (the ingest API answers 503) and the health check reports "not ready"; consumers
///     wait on <see cref="WaitAsync" />.
/// </summary>
public sealed class RabbitMqConnection(IOptions<RabbitMqSettings> options, ILogger<RabbitMqConnection> logger)
    : BackgroundService
{
    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);

    private readonly TaskCompletionSource<IConnection> _ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private IConnection? _connection;

    /// <summary>True while the connection is open (false before the first connect and during a recovery).</summary>
    public bool IsConnected => _connection is { IsOpen: true };

    /// <summary>The connection once it has opened at least once; it may be recovering.</summary>
    public IConnection? Current => _connection;

    /// <summary>Completes when the connection first opens.</summary>
    public Task<IConnection> WaitAsync(CancellationToken ct) => _ready.Task.WaitAsync(ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var factory = new ConnectionFactory
        {
            HostName = settings.Host,
            Port = settings.Port,
            UserName = settings.Username,
            Password = settings.Password,
            VirtualHost = settings.VirtualHost,
            AutomaticRecoveryEnabled = true,
            TopologyRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
            ClientProvidedName = AppDomain.CurrentDomain.FriendlyName
        };

        var delay = FirstDelay;
        for (var attempt = 1; !stoppingToken.IsCancellationRequested; attempt++)
            try
            {
                var connection = await factory.CreateConnectionAsync(stoppingToken);
                connection.ConnectionShutdownAsync += OnShutdownAsync;
                connection.RecoverySucceededAsync += OnRecoveredAsync;
                _connection = connection;
                logger.LogInformation("Connected to RabbitMQ at {Host}", settings.Host);
                _ready.TrySetResult(connection);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // The first failure and then every tenth, so a long outage does not flood the log.
                if (attempt == 1 || attempt % 10 == 0)
                    logger.LogWarning("RabbitMQ at {Host} is not reachable yet (attempt {Attempt}): {Error}. Retrying",
                        settings.Host, attempt, ex.Message);

                var jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(0, 500));
                try
                {
                    await Task.Delay(delay + jitter, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxDelay.Ticks));
            }

        _ready.TrySetCanceled(stoppingToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_connection is null) return;

        try
        {
            await _connection.CloseAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Closing the RabbitMQ connection failed");
        }

        await _connection.DisposeAsync();
    }

    private Task OnShutdownAsync(object sender, ShutdownEventArgs e)
    {
        if (e.Initiator != ShutdownInitiator.Application)
            logger.LogWarning("RabbitMQ connection lost ({Reason}); recovering", e.ReplyText);
        return Task.CompletedTask;
    }

    private Task OnRecoveredAsync(object sender, AsyncEventArgs e)
    {
        logger.LogInformation("RabbitMQ connection recovered");
        return Task.CompletedTask;
    }
}

/// <summary>Ready only while the RabbitMQ connection is open.</summary>
public sealed class RabbitMqHealthCheck(RabbitMqConnection connection) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        return Task.FromResult(connection.IsConnected
            ? HealthCheckResult.Healthy("connected")
            : HealthCheckResult.Unhealthy("not connected to RabbitMQ"));
    }
}

/// <summary>The broker cannot take the message now (not connected, nacked, unroutable or no confirm in time).</summary>
public sealed class BrokerUnavailableException(string message, Exception? inner = null)
    : Exception(message, inner);
