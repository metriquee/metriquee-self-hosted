using Metriquee.Shared.Rollups;

namespace Metriquee.Shared.Retention;

/// <summary>
///     A collection of app telemetry: its retention kind and the time field <c>ExpireAt</c> is computed from.
///     <see cref="FixedDays" /> overrides the app's days for that kind (minute rollups are always kept 30 days).
/// </summary>
public sealed record TelemetryCollection(string Collection, RetentionKind Kind, string TimeField)
{
    public int? FixedDays { get; init; }

    public int? DaysFor(RetentionPolicy retention) => FixedDays ?? retention.DaysFor(Kind);
}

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
    public const string Spans = "spans";

    /// <summary>The field every expiring document carries (TTL index, expireAfterSeconds 0).</summary>
    public const string ExpireAtField = "ExpireAt";

    public static IReadOnlyList<TelemetryCollection> All { get; } =
    [
        new(HttpEvents, RetentionKind.Http, "Timestamp"),
        new(HttpBodies, RetentionKind.Http, "Timestamp"),
        new(HttpRollups.Minute, RetentionKind.Http, "T") { FixedDays = HttpRollups.MinuteDays },
        new(HttpRollups.Hour, RetentionKind.Http, "T"),
        // OpenTelemetry spans are kept as long as the requests they belong to.
        new(Spans, RetentionKind.Http, "Timestamp"),
        new(ExceptionEvents, RetentionKind.Exceptions, "Timestamp"),
        new(ExceptionIssues, RetentionKind.Exceptions, "LastSeen"),
        new(MetricsEvents, RetentionKind.Metrics, "Timestamp"),
        new(SdkDrops, RetentionKind.Metrics, "Timestamp"),
        new(HealthEvents, RetentionKind.Health, "Timestamp"),
        // Uptime runs and outages follow the app's health retention.
        new(Uptime.UptimeStore.Results, RetentionKind.Health, "At"),
        new(Uptime.UptimeStore.Outages, RetentionKind.Health, "StartedAt"),
        new(LogEvents, RetentionKind.Logs, "Timestamp")
    ];

    /// <summary>
    ///     The <c>eventType</c> of a kind's documents in the Elasticsearch <c>log-events</c> data stream; null for
    ///     metrics, which are not indexed.
    /// </summary>
    public static string? SearchEventType(RetentionKind kind) => kind switch
    {
        RetentionKind.Http => "http",
        RetentionKind.Exceptions => "exception",
        RetentionKind.Metrics => null,
        RetentionKind.Health => "health",
        RetentionKind.Logs => "log",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}
