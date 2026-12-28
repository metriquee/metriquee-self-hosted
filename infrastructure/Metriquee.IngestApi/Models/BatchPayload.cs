using Metriquee.Shared.Contracts;

namespace Metriquee.IngestApi.Models;

public sealed record BatchPayload
{
    public required DateTimeOffset FlushedAt { get; init; }

    // Process-wide resource tags from the agent (see ResourceOptions). Nullable for older agents.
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
}
