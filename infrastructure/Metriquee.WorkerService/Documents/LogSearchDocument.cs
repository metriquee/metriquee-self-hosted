using System.Text.Json.Serialization;

namespace Metriquee.WorkerService.Documents;

public sealed class LogSearchDocument
{
    public required string Id { get; set; }
    public required string AppId { get; set; }

    // Process-wide resource tags from the agent batch (null for older agents).
    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }

    // Data streams require the event time in @timestamp.
    [JsonPropertyName("@timestamp")] public required DateTimeOffset Timestamp { get; set; }
    public required string EventType { get; set; }
    public string? TraceId { get; set; }
    public string? Path { get; set; }
    public string? Method { get; set; }
    public int? StatusCode { get; set; }
    public double? DurationMs { get; set; }

    // Exception fields
    public string? ExceptionType { get; set; }
    public string? ExceptionMessage { get; set; }

    // Health fields
    public string? HealthCategory { get; set; }
    public string? HealthStatus { get; set; }

    // Log fields
    public string? Level { get; set; }
    public string? Category { get; set; }

    // Metrics fields
    public double? CpuPercent { get; set; }
    public long? MemoryBytes { get; set; }

    /// <summary>Concatenated normalized text for full-text search.</summary>
    public required string SearchText { get; set; }
}