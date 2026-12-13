namespace Metriquee.Shared.Retention;

/// <summary>The kinds of telemetry that each have their own retention.</summary>
public enum RetentionKind
{
    Http,
    Exceptions,
    Metrics,
    Health,
    Logs
}

/// <summary>
///     How many days each kind of an app's telemetry is kept; null keeps it without limit. Stored on the app
///     (<c>app_registry</c>) and, as the defaults a new app starts from, in <c>platform_settings</c>. Every
///     stored document gets <c>ExpireAt</c> = its timestamp + the days (none when unlimited), and a Mongo TTL
///     index removes it then.
/// </summary>
public sealed class RetentionPolicy
{
    public const int MinDays = 1;
    public const int MaxDays = 3650;

    /// <summary>HTTP events and their bodies.</summary>
    public int? HttpDays { get; set; } = 7;

    /// <summary>Exception occurrences (an issue lives as long as its latest occurrence).</summary>
    public int? ExceptionDays { get; set; } = 30;

    /// <summary>Runtime metrics and the SDK's dropped-event reports.</summary>
    public int? MetricsDays { get; set; } = 7;

    public int? HealthDays { get; set; } = 7;
    public int? LogDays { get; set; } = 7;

    /// <summary>7 / 30 / 7 / 7 / 7 days, until an operator changes the defaults in Settings.</summary>
    public static RetentionPolicy Defaults => new();

    public int? DaysFor(RetentionKind kind) => kind switch
    {
        RetentionKind.Http => HttpDays,
        RetentionKind.Exceptions => ExceptionDays,
        RetentionKind.Metrics => MetricsDays,
        RetentionKind.Health => HealthDays,
        RetentionKind.Logs => LogDays,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    /// <summary>When a document of this kind with this timestamp expires; null when kept without limit.</summary>
    public DateTime? ExpireAt(RetentionKind kind, DateTimeOffset timestamp) =>
        DaysFor(kind) is { } days ? timestamp.UtcDateTime.AddDays(days) : null;

    /// <summary>The kinds whose days differ between the two policies.</summary>
    public IReadOnlyList<RetentionKind> ChangedFrom(RetentionPolicy other) =>
        Enum.GetValues<RetentionKind>().Where(k => DaysFor(k) != other.DaysFor(k)).ToList();

    public static bool IsValidDays(int? days) => days is null or >= MinDays and <= MaxDays;

    public bool IsValid => Enum.GetValues<RetentionKind>().All(k => IsValidDays(DaysFor(k)));
}
