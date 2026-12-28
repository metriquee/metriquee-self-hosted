namespace Metriquee.Shared.Contracts;

public sealed record BatchLogReceived
{
    /// <summary>The app the batch belongs to, from the ingest key that authenticated it. The key itself never travels.</summary>
    public required string AppId { get; init; }

    /// <summary>Which of the app's ingest keys sent the batch.</summary>
    public required string KeyId { get; init; }

    public required DateTimeOffset FlushedAt { get; init; }
    public required DateTimeOffset ReceivedAt { get; init; }

    // Process-wide resource tags from the agent (see ResourceOptions). Nullable for older agents that
    // predate tagging.
    public string? Environment { get; init; }
    public string? Release { get; init; }
    public string? Host { get; init; }

    /// <summary>Stable id of this batch; a resend of the same batch carries the same id. Null for older SDKs.</summary>
    public Guid? BatchId { get; init; }

    /// <summary>
    ///     Events the SDK dropped since its last accepted batch because its in-memory queue was full (the
    ///     platform was unreachable for long). Sent with the next batch; null or 0 when none were dropped.
    /// </summary>
    public long? DroppedEvents { get; init; }

    /// <summary>The SDK that sent the batch; null for SDKs that do not say (.NET up to now).</summary>
    public SdkInfoDto? Sdk { get; init; }

    public List<HttpEventDto> HttpEvents { get; init; } = [];
    public List<ExceptionEventDto> ExceptionEvents { get; init; } = [];
    public List<MetricsEventDto> MetricsEvents { get; init; } = [];
    public List<HealthEventDto> HealthEvents { get; init; } = [];
    public List<LogEventDto> LogEvents { get; init; } = [];

    /// <summary>OpenTelemetry spans, received over OTLP (<c>/v1/traces</c>).</summary>
    public List<SpanDto> Spans { get; init; } = [];
}

/// <summary>Which SDK sent a batch (every field optional).</summary>
public sealed record SdkInfoDto
{
    /// <summary>The package, e.g. <c>@metriquee/node</c>.</summary>
    public string? Name { get; init; }

    public string? Version { get; init; }

    /// <summary>The app's language (see <see cref="SdkLanguages" />); decides how stack traces are read.</summary>
    public string? Language { get; init; }
}

/// <summary>Values of <see cref="SdkInfoDto.Language" /> the platform treats specially.</summary>
public static class SdkLanguages
{
    /// <summary>JavaScript and TypeScript on Node.js.</summary>
    public const string JavaScript = "javascript";
}

/// <summary>One OpenTelemetry span, flattened from OTLP. Ids are lowercase hex (W3C trace context).</summary>
public sealed record SpanDto
{
    public required string TraceId { get; init; }
    public required string SpanId { get; init; }
    public string? ParentSpanId { get; init; }
    public required string Name { get; init; }

    /// <summary>internal, server, client, producer or consumer.</summary>
    public required string Kind { get; init; }

    public required DateTimeOffset StartTime { get; init; }

    /// <summary>Milliseconds, from the span's start and end times.</summary>
    public required double DurationMs { get; init; }

    /// <summary>unset, ok or error.</summary>
    public required string Status { get; init; }

    public string? StatusMessage { get; init; }

    /// <summary>The resource's <c>service.name</c>.</summary>
    public string? Service { get; init; }

    /// <summary>The instrumentation scope (the ActivitySource or library that made the span).</summary>
    public string? Scope { get; init; }

    public IReadOnlyDictionary<string, string>? Attributes { get; init; }
    public IReadOnlyList<SpanEventItemDto>? Events { get; init; }
}

/// <summary>A timestamped event on a span (for example an exception the instrumentation recorded).</summary>
public sealed record SpanEventItemDto
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string Name { get; init; }
    public IReadOnlyDictionary<string, string>? Attributes { get; init; }
}

public sealed record HttpEventDto
{
    /// <summary>Stable id the SDK gives the event; a resend of the same event carries the same id. Null for older SDKs.</summary>
    public Guid? Id { get; init; }

    public required DateTimeOffset Timestamp { get; init; }
    public required string Path { get; init; }

    /// <summary>The route template that handled the request ("/orders/{id}"); null when no routed endpoint ran.</summary>
    public string? Route { get; init; }

    public required string Method { get; init; }
    public required int StatusCode { get; init; }
    /// <summary>Milliseconds, 0.1 ms precision.</summary>
    public required double DurationMs { get; init; }
    public required IReadOnlyDictionary<string, string?[]> Headers { get; init; }
    /// <summary>Real size of the request / response body in bytes (counted, not only Content-Length).</summary>
    public long? RequestSizeBytes { get; init; }

    public long? ResponseSizeBytes { get; init; }
    public string? RequestBody { get; init; }
    public string? ResponseBody { get; init; }

    /// <summary>What happened to each body: see <see cref="BodyStatus" />. Null from older SDKs.</summary>
    public string? RequestBodyStatus { get; init; }

    public string? ResponseBodyStatus { get; init; }

    /// <summary>Media type of each body (e.g. <c>application/pdf</c>), without parameters.</summary>
    public string? RequestContentType { get; init; }

    public string? ResponseContentType { get; init; }
    public required string TraceId { get; init; }

    /// <summary>The request's user and tags, set by the app with <c>IMetriquee.SetUser / SetTag</c>.</summary>
    public EventUserDto? User { get; init; }

    public IReadOnlyDictionary<string, string>? Tags { get; init; }

    /// <summary>
    ///     The SDK's HTTP sample rate this request was kept at (0 &lt; rate &lt; 1); null when every such request
    ///     is sent. The request is counted as 1 / rate requests.
    /// </summary>
    public double? SampleRate { get; init; }
}

/// <summary>Who made a request (every field optional).</summary>
public sealed record EventUserDto
{
    public string? Id { get; init; }
    public string? Email { get; init; }
    public string? Name { get; init; }
}

/// <summary>Body status values the SDK reports for a captured request or response body.</summary>
public static class BodyStatus
{
    /// <summary>The whole (masked) body was sent.</summary>
    public const string Full = "full";

    /// <summary>The masked body was cut at the size limit; the size field has the real size.</summary>
    public const string Truncated = "truncated";

    /// <summary>A content type that is not captured as text; only type and size are sent.</summary>
    public const string Binary = "binary";

    /// <summary>Too large to mask safely, so not sent.</summary>
    public const string TooLarge = "too_large";

    /// <summary>Could not be masked (e.g. declared JSON that does not parse), so not sent.</summary>
    public const string Unmaskable = "unmaskable";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { Full, Truncated, Binary, TooLarge, Unmaskable };
}

public sealed record ExceptionEventDto
{
    /// <summary>Stable id the SDK gives the event; a resend of the same event carries the same id. Null for older SDKs.</summary>
    public Guid? Id { get; init; }

    public required DateTimeOffset Timestamp { get; init; }
    public required string Type { get; init; }
    public required string Message { get; init; }
    public required string StackTrace { get; init; }
    public InnerExceptionInfoDto? InnerException { get; init; }
    public required string TraceId { get; init; }
    public string? Path { get; init; }
    public string? Route { get; init; }
    public string? Method { get; init; }
    public EventUserDto? User { get; init; }
    public IReadOnlyDictionary<string, string>? Tags { get; init; }

    /// <summary>True when the app sent it with <c>IMetriquee.CaptureException</c>, false when it was unhandled.</summary>
    public bool Handled { get; init; }
}

public sealed record InnerExceptionInfoDto
{
    public required string Type { get; init; }
    public required string Message { get; init; }
    public string? StackTrace { get; init; }
    public InnerExceptionInfoDto? InnerException { get; init; }
}

public sealed record MetricsEventDto
{
    /// <summary>Stable id the SDK gives the event; a resend of the same event carries the same id. Null for older SDKs.</summary>
    public Guid? Id { get; init; }

    public required DateTimeOffset Timestamp { get; init; }
    public double? CpuProcessPercent { get; init; }
    public long? WorkingSetBytes { get; init; }
    public long? ManagedHeapBytes { get; init; }

    // .NET only; null from the SDKs of other languages.
    public int? Gen0Collections { get; init; }
    public int? Gen1Collections { get; init; }
    public int? Gen2Collections { get; init; }
    public int? ThreadPoolAvailableWorkerThreads { get; init; }
    public int? ThreadPoolAvailableIoThreads { get; init; }
    public int? ThreadPoolMaxWorkerThreads { get; init; }
    public int? ThreadPoolMaxIoThreads { get; init; }

    // Node.js only: how late the event loop ran its timers since the previous sample, average and 99th percentile.
    public double? EventLoopDelayMs { get; init; }
    public double? EventLoopDelayP99Ms { get; init; }

    public double? RequestsPerSecond { get; init; }
}

public sealed record HealthEventDto
{
    /// <summary>Stable id the SDK gives the event; a resend of the same event carries the same id. Null for older SDKs.</summary>
    public Guid? Id { get; init; }

    public required DateTimeOffset Timestamp { get; init; }
    public required string Category { get; init; }
    public required string Status { get; init; }
    public required IReadOnlyDictionary<string, HealthEntryDto> Entries { get; init; }
}

public sealed record HealthEntryDto
{
    public required string Status { get; init; }
    public string? Description { get; init; }
    public string? ExceptionMessage { get; init; }
    public IReadOnlyDictionary<string, object?>? Data { get; init; }
    public TimeSpan Duration { get; init; }

    // Custom-check metadata: how often the check runs and when it last ran.
    public int? IntervalSeconds { get; init; }
    public DateTimeOffset? LastCheckedAt { get; init; }
}
/// <summary>One ILogger entry of the app (SDK <c>MetriqueeLoggerProvider</c>).</summary>
public sealed record LogEventDto
{
    /// <summary>Stable id the SDK gives the event; a resend of the same event carries the same id.</summary>
    public Guid? Id { get; init; }

    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>Trace, Debug, Information, Warning, Error or Critical.</summary>
    public required string Level { get; init; }

    public required string Category { get; init; }
    public required string Message { get; init; }
    public string? MessageTemplate { get; init; }
    public int? EventId { get; init; }
    public string? EventName { get; init; }
    public IReadOnlyDictionary<string, string?>? Properties { get; init; }
    public string? ExceptionType { get; init; }
    public string? Exception { get; init; }
    public string? TraceId { get; init; }
    public string? SpanId { get; init; }
}

/// <summary>Log levels as the SDK sends them, in increasing severity.</summary>
public static class LogLevels
{
    public static readonly IReadOnlyList<string> All =
        ["Trace", "Debug", "Information", "Warning", "Error", "Critical"];

    /// <summary>The canonical spelling of a level name (any case), or null when unknown.</summary>
    public static string? Normalize(string? level) =>
        All.FirstOrDefault(l => string.Equals(l, level?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The given level and every more severe one.</summary>
    public static IReadOnlyList<string> AtLeast(string level)
    {
        var index = All.ToList().FindIndex(l => string.Equals(l, level, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? All : All.Skip(index).ToList();
    }
}
