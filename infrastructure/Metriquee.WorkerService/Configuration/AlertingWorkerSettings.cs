namespace Metriquee.WorkerService.Configuration;

/// <summary>
///     Worker-side alerting knobs (config section <c>Alerting</c>). The threshold evaluator runs on a fixed
///     cadence; the inline detector and the delivery consumer have no cadence of their own.
/// </summary>
public sealed class AlertingWorkerSettings
{
    public const string SectionName = "Alerting";

    /// <summary>Master switch for the scheduled threshold evaluator (inline detection + delivery stay on).</summary>
    public bool EvaluatorEnabled { get; init; } = true;

    /// <summary>How often the threshold evaluator sweeps enabled window-based rules.</summary>
    public int EvaluationIntervalSeconds { get; init; } = 60;
}
