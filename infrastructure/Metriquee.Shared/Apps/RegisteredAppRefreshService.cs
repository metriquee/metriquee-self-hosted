using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Metriquee.Shared.Apps;

/// <summary>
///     Loads every registered app into the <see cref="RegisteredAppStore" /> cache when the host starts
///     (before the ingest API serves requests), then reloads it in full every
///     <see cref="AppRegistryOptions.RefreshSeconds" /> as a fallback for a missed change event. A failed
///     reload (e.g. Mongo briefly unavailable) is logged, retried after a short delay, and the last good
///     snapshot is kept — never fatal to the host.
/// </summary>
public sealed class RegisteredAppRefreshService(
    RegisteredAppStore store,
    AppRegistryOptions options,
    ILogger<RegisteredAppRefreshService> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private bool _lastRefreshFailed;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // Hosted services start before the web server, so the first request already sees every key.
        await TryRefreshAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(5, options.RefreshSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_lastRefreshFailed ? RetryDelay : interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            await TryRefreshAsync(stoppingToken);
        }
    }

    private async Task TryRefreshAsync(CancellationToken ct)
    {
        try
        {
            await store.RefreshAsync(ct);
            _lastRefreshFailed = false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _lastRefreshFailed = true;
            logger.LogWarning(ex, "app_registry cache refresh failed; using last snapshot");
        }
    }
}
