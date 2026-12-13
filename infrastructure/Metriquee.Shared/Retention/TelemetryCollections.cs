namespace Metriquee.Shared.Retention;

/// <summary>
///     The Mongo collections the worker writes an app's telemetry to, with the retention kind and the
///     timestamp field its <c>ExpireAt</c> is computed from. Retention changes and app deletion go through
///     this list, so a new collection must be added here.
/// </summary>
public static class TelemetryCollections
{
    public const string HttpEvents = "http_events";
    public const string HttpBodies = "http_bodies";
    public const string ExceptionEvents = "exception_events";
    public const string ExceptionIssues = "exception_issues";
    public const string MetricsEvents = "metrics_events";
    public const string HealthEvents = "health_events";
    public const string LogEvents = "log_events";
    public const string SdkDrops = "sdk_drops";

    /// <summary>The field every expiring document carries (TTL index, expireAfterSeconds 0).</summary>
    public const string ExpireAtField = "ExpireAt";

    public static IReadOnlyList<(string Collection, RetentionKind Kind, string TimeField)> All { get; } =
    [
        (HttpEvents, RetentionKind.Http, "Timestamp"),
        (HttpBodies, RetentionKind.Http, "Timestamp"),
        (ExceptionEvents, RetentionKind.Exceptions, "Timestamp"),
        (ExceptionIssues, RetentionKind.Exceptions, "LastSeen"),
        (MetricsEvents, RetentionKind.Metrics, "Timestamp"),
        (SdkDrops, RetentionKind.Metrics, "Timestamp"),
        (HealthEvents, RetentionKind.Health, "Timestamp"),
        (LogEvents, RetentionKind.Logs, "Timestamp")
    ];

    /// <summary>The <c>eventType</c> of a kind's documents in the Elasticsearch <c>log-events</c> data stream.</summary>
    public static string SearchEventType(RetentionKind kind) => kind switch
    {
        RetentionKind.Http => "http",
        RetentionKind.Exceptions => "exception",
        RetentionKind.Metrics => "metrics",
        RetentionKind.Health => "health",
        RetentionKind.Logs => "log",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}
