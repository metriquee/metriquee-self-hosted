using System.Text;
using Metriquee.Shared.Alerting;
using Metriquee.Shared.Apps;

namespace Metriquee.WorkerService.Alerting;

/// <summary>
///     Inline (event-driven) alert detection — the cheap half of M5 that runs as the worker processes a
///     batch, because it already sees every event. Handles <c>new-exception-issue</c>,
///     <c>exception-regression</c> (fed by the issue upsert's transitions) and <c>health-degraded</c>. For
///     each matching enabled rule whose <c>EnvironmentFilter</c> allows the batch's environment it asks
///     <see cref="AlertSink" /> to fire (which enforces cooldown). Window/threshold conditions are handled
///     separately by <c>AlertEvaluatorService</c>.
/// </summary>
public sealed class AlertDetector(
    AlertRuleStore rules, RegisteredAppStore apps, AlertSink sink, ILogger<AlertDetector> logger)
{
    public async Task EmitIssueAlertsAsync(
        string apiKey, string? environment, IReadOnlyList<IssueTransition> transitions, CancellationToken ct)
    {
        if (transitions.Count == 0) return;

        var appId = AppId.Compute(apiKey);
        var relevant = await RulesForAsync(appId, environment, ct,
            AlertConditions.NewExceptionIssue, AlertConditions.ExceptionRegression);
        if (relevant.Count == 0) return;

        var appName = apps.ByAppId(appId)?.Name;

        foreach (var rule in relevant)
        {
            var wanted = rule.ConditionType == AlertConditions.NewExceptionIssue
                ? IssueTransitionKind.New
                : IssueTransitionKind.Regressed;

            foreach (var t in transitions)
            {
                if (t.Kind != wanted) continue;

                var verb = wanted == IssueTransitionKind.New ? "New exception" : "Exception regressed";
                await sink.FireAsync(rule, $"{rule.Id}:{t.IssueKey}", appId, appName, environment,
                    summary: $"{verb}: {t.Type}",
                    observed: Truncate($"{t.Type}: {t.Message}", 240),
                    deepLink: ExceptionLink(appId, t.Type, t.Message), ct);
            }
        }
    }

    public async Task EmitHealthAlertsAsync(
        string apiKey, string? environment, IReadOnlyList<HealthSignal> degraded, CancellationToken ct)
    {
        if (degraded.Count == 0) return;

        var appId = AppId.Compute(apiKey);
        var relevant = await RulesForAsync(appId, environment, ct, AlertConditions.HealthDegraded);
        if (relevant.Count == 0) return;

        var appName = apps.ByAppId(appId)?.Name;

        foreach (var rule in relevant)
        foreach (var signal in degraded)
            await sink.FireAsync(rule, $"{rule.Id}:{signal.Category}", appId, appName, environment,
                summary: $"Health {signal.Status}: {signal.Category}",
                observed: $"status={signal.Status}",
                deepLink: $"/apps/{appId}/health", ct);
    }

    // Enabled rules for the app (incl. global "*") matching one of the given conditions and the env filter.
    private async Task<IReadOnlyList<AlertRuleDocument>> RulesForAsync(
        string appId, string? environment, CancellationToken ct, params string[] conditions)
    {
        try
        {
            var all = await rules.ListForAppAsync(appId, ct);
            return all.Where(r => r.Enabled
                                  && conditions.Contains(r.ConditionType)
                                  && EnvMatches(r.EnvironmentFilter, environment)).ToList();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not load alert rules for {AppId}; skipping detection", appId);
            return [];
        }
    }

    private static bool EnvMatches(string? filter, string? env) =>
        string.IsNullOrEmpty(filter) || string.Equals(filter, env, StringComparison.OrdinalIgnoreCase);

    // Mirrors the query API's groupId = base64url(type "\n" message) so the link resolves a real group.
    private static string ExceptionLink(string appId, string type, string message)
    {
        var groupId = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{type}\n{message}"))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"/apps/{appId}/exceptions/{groupId}";
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}
