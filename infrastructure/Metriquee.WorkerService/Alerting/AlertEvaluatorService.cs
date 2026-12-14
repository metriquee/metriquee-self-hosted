using Metriquee.Shared.Slo;
using Metriquee.Shared.Alerting;
using Metriquee.Shared.Apps;
using Metriquee.WorkerService.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Alerting;

/// <summary>
///     The scheduled half of M5: every <c>EvaluationIntervalSeconds</c> it sweeps enabled window/threshold
///     rules (error-rate, latency-p95, cpu, memory, no-data), runs the matching aggregation over the rule's
///     window for each target app, and asks <see cref="AlertSink" /> to fire on breach or recover on return
///     to normal. A global (<c>*</c>) rule fans out over every registered app; a scoped rule hits just its
///     app. Cooldown and the one-shot recovery transition are handled by the sink/<see cref="AlertStateStore" />.
/// </summary>
public sealed class AlertEvaluatorService(
    AlertRuleStore ruleStore,
    RegisteredAppStore apps,
    AlertSink sink,
    SloStore slos,
    IMongoDatabase database,
    IOptions<AlertingWorkerSettings> options,
    ILogger<AlertEvaluatorService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.EvaluatorEnabled)
        {
            logger.LogInformation("Alert evaluator disabled (Alerting:EvaluatorEnabled=false)");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(10, settings.EvaluationIntervalSeconds));
        var metrics = new AlertMetrics(database);
        logger.LogInformation("Alert evaluator started (every {Seconds:0}s)", interval.TotalSeconds);

        using var timer = new PeriodicTimer(interval);
        try
        {
            do
            {
                try
                {
                    await EvaluateAllAsync(metrics, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Alert evaluation tick failed; will retry next interval");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private async Task EvaluateAllAsync(AlertMetrics metrics, CancellationToken ct)
    {
        var rules = (await ruleStore.ListAsync(ct))
            .Where(r => r.Enabled && (AlertConditions.IsThreshold(r.ConditionType)
                                      || r.ConditionType == AlertConditions.SloBurn))
            .ToList();
        if (rules.Count == 0) return;

        foreach (var rule in rules)
        foreach (var app in ResolveTargets(rule))
        {
            ct.ThrowIfCancellationRequested();
            await EvaluateRuleForAppAsync(rule, app, metrics, ct);
        }
    }

    private IReadOnlyList<RegisteredAppDocument> ResolveTargets(AlertRuleDocument rule)
    {
        if (rule.AppId == AlertRuleDocument.GlobalAppId) return apps.Snapshot;
        var app = apps.ByAppId(rule.AppId);
        return app is null ? [] : [app];
    }

    private async Task EvaluateRuleForAppAsync(
        AlertRuleDocument rule, RegisteredAppDocument app, AlertMetrics metrics, CancellationToken ct)
    {
        if (rule.ConditionType == AlertConditions.SloBurn)
        {
            await EvaluateSloBurnAsync(rule, app, ct);
            return;
        }

        var windowSeconds = rule.WindowSeconds is > 0 ? rule.WindowSeconds.Value : 300;
        var to = DateTime.UtcNow;
        var from = to.AddSeconds(-windowSeconds);
        var env = rule.EnvironmentFilter;
        var window = Humanize(windowSeconds);

        bool breach;
        string observed;

        switch (rule.ConditionType)
        {
            case AlertConditions.ErrorRate:
            {
                var (count, pct) = await metrics.ErrorRateAsync(app.AppId, from, to, env, ct);
                breach = count > 0 && pct > rule.Threshold;
                observed = $"{pct:0.#}% 5xx over {window} ({count} req)";
                break;
            }
            case AlertConditions.LatencyP95:
            {
                var p95 = await metrics.LatencyP95Async(app.AppId, from, to, env, ct);
                breach = p95 is { } v && v > rule.Threshold;
                observed = p95 is { } pv ? $"p95 {pv:0} ms over {window}" : "no requests";
                break;
            }
            case AlertConditions.Cpu:
            {
                var cpu = await metrics.CpuAvgAsync(app.AppId, from, to, env, ct);
                breach = cpu is { } v && v > rule.Threshold;
                observed = cpu is { } cv ? $"avg CPU {cv:0.#}% over {window}" : "no metrics";
                break;
            }
            case AlertConditions.Memory:
            {
                var mem = await metrics.MemoryAvgAsync(app.AppId, from, to, env, ct);
                breach = mem is { } v && v > rule.Threshold;
                observed = mem is { } mv ? $"avg memory {FormatBytes(mv)} over {window}" : "no metrics";
                break;
            }
            case AlertConditions.NoData:
            {
                var samples = await metrics.MetricsCountAsync(app.AppId, from, to, env, ct);
                breach = samples == 0;
                observed = $"{samples} metric samples in {window}";
                break;
            }
            default:
                return;
        }

        var dedupeKey = $"{rule.Id}:{app.AppId}";
        var deepLink = $"/apps/{app.AppId}/overview";
        var label = ConditionLabel(rule.ConditionType);

        if (breach)
            await sink.FireAsync(rule, dedupeKey, app.AppId, app.Name, env,
                $"{label} on {app.Name}", observed, deepLink, ct);
        else
            await sink.RecoverAsync(rule, dedupeKey, app.AppId, app.Name, env,
                $"{label} recovered on {app.Name}", observed, deepLink, ct);
    }

    /// <summary>
    ///     Fast burn: each of the app's SLOs whose error budget is spent at least <c>Threshold</c> times too fast over
    ///     both the last hour and the last 5 minutes (the short window makes it recover quickly once fixed).
    /// </summary>
    private async Task EvaluateSloBurnAsync(AlertRuleDocument rule, RegisteredAppDocument app, CancellationToken ct)
    {
        var threshold = rule.Threshold ?? 14.4;
        var now = DateTime.UtcNow;
        foreach (var slo in await slos.ListAsync(app.AppId, ct))
        {
            if (!string.IsNullOrEmpty(rule.EnvironmentFilter) && !string.IsNullOrEmpty(slo.Environment)
                && !string.Equals(rule.EnvironmentFilter, slo.Environment, StringComparison.OrdinalIgnoreCase))
                continue;

            var hour = await slos.CountsAsync(slo, now.AddHours(-1), now, "hour", ct);
            var five = await slos.CountsAsync(slo, now.AddMinutes(-5), now, "hour", ct);
            var longBurn = SloMath.BurnRate(slo, hour.Sum(c => c.Total), hour.Sum(c => c.Bad));
            var shortBurn = SloMath.BurnRate(slo, five.Sum(c => c.Total), five.Sum(c => c.Bad));

            var key = $"{rule.Id}:{app.AppId}:{slo.Id}";
            var deepLink = $"/apps/{app.AppId}/slos";
            var observed = $"{slo.Name}: burn rate {longBurn ?? 0:0.#}× over 1h, {shortBurn ?? 0:0.#}× over 5m " +
                           $"(objective {slo.ObjectivePercent}%)";
            if (longBurn >= threshold && shortBurn >= threshold)
                await sink.FireAsync(rule, key, app.AppId, app.Name, slo.Environment,
                    $"SLO {slo.Name} is burning its error budget on {app.Name}", observed, deepLink, ct);
            else
                await sink.RecoverAsync(rule, key, app.AppId, app.Name, slo.Environment,
                    $"SLO {slo.Name} burn rate is back to normal on {app.Name}", observed, deepLink, ct);
        }
    }

    private static string ConditionLabel(string condition) => condition switch
    {
        AlertConditions.ErrorRate => "5xx error rate",
        AlertConditions.LatencyP95 => "Latency p95",
        AlertConditions.Cpu => "CPU",
        AlertConditions.Memory => "Memory",
        AlertConditions.NoData => "No data",
        _ => condition
    };

    private static string Humanize(int seconds) => seconds switch
    {
        < 60 => $"{seconds}s",
        < 3600 => $"{seconds / 60}m",
        _ => $"{seconds / 3600}h"
    };

    private static string FormatBytes(double bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (1L << 30):0.#} GB",
        >= 1L << 20 => $"{bytes / (1L << 20):0.#} MB",
        >= 1L << 10 => $"{bytes / (1L << 10):0.#} KB",
        _ => $"{bytes:0} B"
    };
}
