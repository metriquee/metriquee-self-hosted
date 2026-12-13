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

    public List<HttpEventDto> HttpEvents { get; init; } = [];
    public List<ExceptionEventDto> ExceptionEvents { get; init; } = [];
    public List<MetricsEventDto> MetricsEvents { get; init; } = [];
    public List<HealthEventDto> HealthEvents { get; init; } = [];
}

public sealed record HttpEventDto
{
    /// <summary>Stable id the SDK gives the event; a resend of the same event carries the same id. Null for older SDKs.</summary>
    public Guid? Id { get; init; }

    public required DateTimeOffset Timestamp { get; init; }
    public required string Path { get; init; }
    public required string Method { get; init; }
    public required int StatusCode { get; init; }
    public required long DurationMs { get; init; }
    public required IReadOnlyDictionary<string, string?[]> Headers { get; init; }
    public long? RequestSizeBytes { get; init; }
    public long? ResponseSizeBytes { get; init; }
    public string? RequestBody { get; init; }
    public string? ResponseBody { get; init; }
    public required string TraceId { get; init; }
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
    public string? Method { get; init; }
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
    public int Gen0Collections { get; init; }
    public int Gen1Collections { get; init; }
    public int Gen2Collections { get; init; }
    public int ThreadPoolAvailableWorkerThreads { get; init; }
    public int ThreadPoolAvailableIoThreads { get; init; }
    public int ThreadPoolMaxWorkerThreads { get; init; }
    public int ThreadPoolMaxIoThreads { get; init; }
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