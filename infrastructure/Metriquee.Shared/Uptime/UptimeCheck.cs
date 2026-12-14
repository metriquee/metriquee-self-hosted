using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Uptime;

/// <summary>
///     A URL the worker requests every 1–5 minutes on behalf of an app (<c>uptime_checks</c>). It passes when the
///     request completes in time, the status code is expected, the keyword (if any) is in the body and the latency is
///     under the limit (if any). The run state (status, last result, certificate expiry) is kept on the document.
/// </summary>
public sealed class UptimeCheckDocument
{
    public const int MinIntervalSeconds = 60;
    public const int MaxIntervalSeconds = 300;

    [BsonId] public string Id { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;

    /// <summary>GET or HEAD.</summary>
    public string Method { get; set; } = "GET";

    public int IntervalSeconds { get; set; } = 60;
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>Accepted status codes: lowest and highest (200–399 by default).</summary>
    public int ExpectedStatusMin { get; set; } = 200;
    public int ExpectedStatusMax { get; set; } = 399;

    /// <summary>Text that must appear in the response body (case-sensitive); null: not checked.</summary>
    public string? Keyword { get; set; }

    /// <summary>A slower response counts as a failure; null: not checked.</summary>
    public int? MaxLatencyMs { get; set; }

    public bool Enabled { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    // Run state, written by the worker.
    public DateTime NextRunAt { get; set; }
    public string Status { get; set; } = UptimeStatus.Pending;
    public DateTime? StatusSince { get; set; }
    public DateTime? LastCheckedAt { get; set; }
    public int? LastStatusCode { get; set; }
    public double? LastLatencyMs { get; set; }
    public string? LastError { get; set; }

    /// <summary>The HTTPS certificate's expiry, as last seen; null for plain HTTP or before the first run.</summary>
    public DateTime? CertExpiresAt { get; set; }
}

public static class UptimeStatus
{
    public const string Pending = "pending";
    public const string Up = "up";
    public const string Down = "down";
}

/// <summary>One run of a check (<c>uptime_results</c>); kept as long as the app keeps health data.</summary>
public sealed class UptimeResultDocument
{
    [BsonId] public MongoDB.Bson.ObjectId Id { get; set; }
    public string CheckId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public DateTime At { get; set; }
    public bool Up { get; set; }
    public int? StatusCode { get; set; }
    public double? LatencyMs { get; set; }
    public string? Error { get; set; }
    public DateTime? ExpireAt { get; set; }
}

/// <summary>A period a check was down (<c>uptime_outages</c>); <see cref="EndedAt" /> is null while it lasts.</summary>
public sealed class UptimeOutageDocument
{
    [BsonId] public MongoDB.Bson.ObjectId Id { get; set; }
    public string CheckId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? Reason { get; set; }
    public DateTime? ExpireAt { get; set; }
}
