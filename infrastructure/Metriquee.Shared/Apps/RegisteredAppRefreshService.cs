using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Metriquee.Shared.Apps;

/// <summary>
///     Periodically refreshes the <see cref="RegisteredAppStore" /> cache. A failed refresh (e.g. Mongo
///     briefly unavailable) is logged and the last good snapshot is kept — never fatal to the host.
/// </summary>
public sealed class RegisteredAppRefreshService(
    RegisteredAppStore store,
    AppRegistryOptions options,
    ILogger<RegisteredAppRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(Math.Max(5, options.RefreshSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await store.RefreshAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "app_registry cache refresh failed; using last snapshot");
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}