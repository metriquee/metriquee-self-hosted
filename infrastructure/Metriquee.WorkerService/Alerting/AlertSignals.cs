namespace Metriquee.WorkerService.Alerting;

/// <summary>How an exception issue changed on ingest — the two transitions alerting subscribes to.</summary>
public enum IssueTransitionKind
{
    New,
    Regressed
}

/// <summary>
///     A detected change to an exception issue, produced by the worker's issue upsert and consumed by
///     <see cref="AlertDetector" />. Carries the natural keys needed to dedupe and to build a deep link.
/// </summary>
public readonly record struct IssueTransition(string IssueKey, string Type, string Message, IssueTransitionKind Kind);

/// <summary>A degraded health observation (status != Healthy) collected from a batch.</summary>
public readonly record struct HealthSignal(string Category, string Status);
