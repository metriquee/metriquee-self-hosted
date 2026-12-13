using System.Text.Json.Serialization;

namespace Metriquee.QueryApi.Storage;

/// <summary>
///     Read model for the Elasticsearch <c>log-events</c> data stream the worker populates (mirror of the
///     worker's <c>LogSearchDocument</c>). Property names are PascalCase to match how the worker's ES
///     source serializer wrote the documents. Only fields the search endpoint surfaces are mapped.
/// </summary>
public sealed class LogSearchReadModel
{
    public string Id { get; set; } = "";
    public string AppId { get; set; } = "";

    public string? Environment { get; set; }
    public string? Release { get; set; }
    public string? Host { get; set; }

    [JsonPropertyName("@timestamp")] public DateTimeOffset Timestamp { get; set; }
    public string EventType { get; set; } = "";
    public string? TraceId { get; set; }
    public string? Path { get; set; }
    public string? Method { get; set; }
    public int? StatusCode { get; set; }
    public double? DurationMs { get; set; }

    public string? ExceptionType { get; set; }
    public string? ExceptionMessage { get; set; }

    public string? Level { get; set; }
    public string? Category { get; set; }

    public string SearchText { get; set; } = "";
}
