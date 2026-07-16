namespace Metriquee.Shared.Configuration;

public sealed class RabbitMqSettings
{
    public const string SectionName = "RabbitMQ";
    public const string ExchangeName = "batch-log-received";
    public const string QueueName = "batch-log-received";

    // Durable fanout used by alerting (M5): detectors / the evaluator publish AlertTriggered here and the
    // worker's delivery consumer drains it. Decoupling detection from delivery keeps ingestion fast and
    // gives the delivery side independent retry/poison handling.
    public const string AlertsExchangeName = "alerts";
    public const string AlertsQueueName = "alerts";

    public required string Host { get; init; }
    public required string Username { get; init; }
    public required string Password { get; init; }
    public string VirtualHost { get; init; } = "/";

    /// <summary>Max processing attempts for a message before it is dropped as poison.</summary>
    public int MaxRetries { get; init; } = 5;

    /// <summary>Delay before requeueing a failed message, to avoid a tight redelivery loop.</summary>
    public int RetryDelayMs { get; init; } = 1000;
}