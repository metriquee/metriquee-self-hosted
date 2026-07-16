using Metriquee.Shared.Contracts;

namespace Metriquee.CollectorApi.Models;

public sealed record BatchPayload
{
    public required string ApiKey { get; init; }
    public required DateTimeOffset FlushedAt { get; init; }

    // Process-wide resource tags from the agent (see ResourceOptions). Nullable for older agents.
    public string? Environment { get; init; }
    public string? Release { get; init; }
    public string? Host { get; init; }

    public List<HttpEventDto> HttpEvents { get; init; } = [];
    public List<ExceptionEventDto> ExceptionEvents { get; init; } = [];
    public List<MetricsEventDto> MetricsEvents { get; init; } = [];
    public List<HealthEventDto> HealthEvents { get; init; } = [];
}