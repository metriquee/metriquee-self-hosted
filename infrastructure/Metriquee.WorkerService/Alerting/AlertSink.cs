using Metriquee.Shared.Alerting;

namespace Metriquee.WorkerService.Alerting;

/// <summary>
///     The single place that turns a "this rule should fire/recover" decision into a queued
///     <see cref="AlertTriggered" />. It owns the cooldown/recovery gate (<see cref="AlertStateStore" />) so
///     both the inline <see cref="AlertDetector" /> and the scheduled <c>AlertEvaluatorService</c> stay free
///     of that bookkeeping, and so the delivery consumer never has to. Best-effort: a storage/publish hiccup
///     is logged, never thrown, so it can't wedge ingestion or the evaluation loop.
/// </summary>
public sealed class AlertSink(AlertStateStore state, IAlertPublisher publisher, ILogger<AlertSink> logger)
{
    /// <summary>Fires the rule for <paramref name="dedupeKey" /> unless it is still within its cooldown.</summary>
    public async Task FireAsync(
        AlertRuleDocument rule, string dedupeKey, string appId, string? appName, string? environment,
        string summary, string? observed, string? deepLink, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        bool claimed;
        try
        {
            claimed = await state.TryBeginFiringAsync(dedupeKey, rule.Id, Cooldown(rule), now, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not claim alert_state for rule {Rule}; skipping fire", rule.Name);
            return;
        }

        if (!claimed) return;
        await PublishAsync(rule, appId, appName, environment, summary, observed, deepLink, now, isRecovery: false, ct);
    }

    /// <summary>Publishes a one-shot recovery for <paramref name="dedupeKey" /> only if it was firing.</summary>
    public async Task RecoverAsync(
        AlertRuleDocument rule, string dedupeKey, string appId, string? appName, string? environment,
        string summary, string? observed, string? deepLink, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        bool recovered;
        try
        {
            recovered = await state.TryRecoverAsync(dedupeKey, now, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not update alert_state for rule {Rule}; skipping recovery", rule.Name);
            return;
        }

        if (!recovered) return;
        await PublishAsync(rule, appId, appName, environment, summary, observed, deepLink, now, isRecovery: true, ct);
    }

    private async Task PublishAsync(
        AlertRuleDocument rule, string appId, string? appName, string? environment,
        string summary, string? observed, string? deepLink, DateTime now, bool isRecovery, CancellationToken ct)
    {
        var message = new AlertTriggered(
            rule.Id, rule.Name, rule.ConditionType, rule.Severity, summary,
            rule.ChannelIds, new DateTimeOffset(now, TimeSpan.Zero), isRecovery,
            appId, appName, environment, observed, deepLink);

        try
        {
            await publisher.PublishAsync(message, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to publish alert for rule {Rule}", rule.Name);
        }
    }

    private static TimeSpan Cooldown(AlertRuleDocument rule) =>
        TimeSpan.FromSeconds(Math.Max(0, rule.CooldownSeconds));
}
