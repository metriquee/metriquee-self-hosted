using Metriquee.Shared.Alerting;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Retention;
using Metriquee.Shared.Uptime;
using Metriquee.WorkerService.Alerting;
using MongoDB.Bson;

namespace Metriquee.WorkerService.Uptime;

/// <summary>
///     Runs the apps' uptime checks from this server: every few seconds it claims the due checks (safe with several
///     worker replicas), requests each URL (a failed run is retried once after 5 s before it counts), stores the
///     result, opens or closes outages, and fires or recovers the app's <c>uptime-down</c> and <c>tls-expiring</c>
///     alert rules.
/// </summary>
public sealed class UptimeCheckService(
    UptimeStore store,
    IUptimeHttp http,
    RegisteredAppStore apps,
    AlertRuleStore rules,
    AlertSink sink,
    ILogger<UptimeCheckService> logger) : BackgroundService
{
    private const int MaxParallel = 8;
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);

    /// <summary>The pause before a failed run is tried again; shorter in tests.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var gate = new SemaphoreSlim(MaxParallel);
        var running = new List<Task>();
        using var timer = new PeriodicTimer(Tick);
        try
        {
            do
            {
                running.RemoveAll(t => t.IsCompleted);
                try
                {
                    while (running.Count < 100 && await store.ClaimDueAsync(DateTime.UtcNow, stoppingToken) is { } check)
                    {
                        await gate.WaitAsync(stoppingToken);
                        running.Add(Task.Run(async () =>
                        {
                            try
                            {
                                await RunAsync(check, stoppingToken);
                            }
                            finally
                            {
                                gate.Release();
                            }
                        }, stoppingToken));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Uptime scheduling failed; will retry");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    /// <summary>Runs one check now and records it.</summary>
    public async Task RunAsync(UptimeCheckDocument check, CancellationToken ct)
    {
        try
        {
            var response = await http.SendAsync(check, ct);
            var failure = UptimeJudge.Failure(check, response);
            if (failure is not null)
            {
                await Task.Delay(RetryDelay, ct);
                response = await http.SendAsync(check, ct);
                failure = UptimeJudge.Failure(check, response);
            }

            var app = apps.ByAppId(check.AppId);
            var result = new UptimeResultDocument
            {
                Id = ObjectId.GenerateNewId(),
                CheckId = check.Id,
                AppId = check.AppId,
                At = DateTime.UtcNow,
                Up = failure is null,
                StatusCode = response.StatusCode,
                LatencyMs = Math.Round(response.LatencyMs, 1),
                Error = failure
            };
            var previous = await store.RecordAsync(check, result, response.CertExpiresAt,
                app?.Retention ?? RetentionPolicy.Defaults, ct);
            await AlertAsync(check, app?.Name, previous, result, response.CertExpiresAt ?? check.CertExpiresAt, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Uptime check {CheckId} ({Url}) could not be run", check.Id, check.Url);
        }
    }

    private async Task AlertAsync(UptimeCheckDocument check, string? appName, string previous,
        UptimeResultDocument result, DateTime? certExpiresAt, CancellationToken ct)
    {
        var appRules = (await rules.ListForAppAsync(check.AppId, ct)).Where(r => r.Enabled).ToList();
        var deepLink = $"/apps/{check.AppId}/uptime";
        var name = appName ?? check.AppId;

        foreach (var rule in appRules.Where(r => r.ConditionType == AlertConditions.UptimeDown))
        {
            var key = $"{rule.Id}:{check.AppId}:{check.Id}";
            if (!result.Up && previous != UptimeStatus.Down)
                await sink.FireAsync(rule, key, check.AppId, appName, null, $"{check.Name} is down ({name})",
                    $"{check.Url}: {result.Error}", deepLink, ct);
            else if (result.Up && previous == UptimeStatus.Down)
                await sink.RecoverAsync(rule, key, check.AppId, appName, null, $"{check.Name} is up again ({name})",
                    $"{check.Url}: {result.StatusCode} in {result.LatencyMs:0} ms", deepLink, ct);
        }

        if (certExpiresAt is not { } expiry) return;
        var daysLeft = (expiry - DateTime.UtcNow).TotalDays;
        foreach (var rule in appRules.Where(r => r.ConditionType == AlertConditions.TlsExpiring))
        {
            var key = $"{rule.Id}:{check.AppId}:{check.Id}";
            var observed = $"{new Uri(check.Url).Host}: certificate expires {expiry:yyyy-MM-dd} ({Math.Floor(daysLeft)} days)";
            if (daysLeft < (rule.Threshold ?? 14))
                await sink.FireAsync(rule, key, check.AppId, appName, null,
                    $"TLS certificate of {check.Name} expires soon ({name})", observed, deepLink, ct);
            else
                await sink.RecoverAsync(rule, key, check.AppId, appName, null,
                    $"TLS certificate of {check.Name} renewed ({name})", observed, deepLink, ct);
        }
    }
}
