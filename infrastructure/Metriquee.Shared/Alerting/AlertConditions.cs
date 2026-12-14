namespace Metriquee.Shared.Alerting;

/// <summary>
///     The condition types an alert rule can watch. Event-driven conditions are detected inline as the
///     worker processes telemetry (cheap — it sees every event); threshold conditions are evaluated by a
///     scheduled query over a window (and so carry a <c>Threshold</c> + <c>WindowSeconds</c>). The actual
///     evaluation/delivery is M5; M4 only persists and validates the rule shape.
/// </summary>
public static class AlertConditions
{
    // Event-driven (no threshold/window).
    public const string NewExceptionIssue = "new-exception-issue";
    public const string ExceptionRegression = "exception-regression";
    public const string HealthDegraded = "health-degraded";

    /// <summary>One of the app's uptime checks failed (and recovers when it passes again).</summary>
    public const string UptimeDown = "uptime-down";

    /// <summary>An uptime check's HTTPS certificate expires within <c>Threshold</c> days.</summary>
    public const string TlsExpiring = "tls-expiring";

    /// <summary>
    ///     One of the app's SLOs spends its error budget at least <c>Threshold</c> times too fast (14.4 is the usual
    ///     fast-burn: 2 % of a 30-day budget in an hour), over both the last hour and the last 5 minutes.
    /// </summary>
    public const string SloBurn = "slo-burn";

    /// <summary>
    ///     Metriquee itself: a service, MongoDB, Elasticsearch or RabbitMQ down for over 2 minutes, or the host
    ///     disk over 90% (System status). Not tied to an app; the worker's <c>PlatformAlertMonitor</c> fires it.
    /// </summary>
    public const string Platform = "platform";

    // Window / threshold-based.
    public const string ErrorRate = "error-rate";   // 5xx % over the window
    public const string LatencyP95 = "latency-p95"; // p95 latency (ms) over the window
    public const string NoData = "no-data";         // no events for N seconds (heartbeat)
    public const string Cpu = "cpu";                // process CPU % over the window
    public const string Memory = "memory";          // working-set bytes over the window

    public static bool IsValid(string? type) => type is
        NewExceptionIssue or ExceptionRegression or HealthDegraded or Platform or
        UptimeDown or TlsExpiring or SloBurn or
        ErrorRate or LatencyP95 or NoData or Cpu or Memory;

    /// <summary>True for conditions evaluated over a time window (so they carry <c>WindowSeconds</c>).</summary>
    public static bool IsThreshold(string? type) => type is
        ErrorRate or LatencyP95 or NoData or Cpu or Memory;

    /// <summary>True for conditions that compare an observed value to a numeric <c>Threshold</c>.</summary>
    public static bool NeedsThreshold(string? type) => type is
        ErrorRate or LatencyP95 or Cpu or Memory or TlsExpiring or SloBurn;
}
