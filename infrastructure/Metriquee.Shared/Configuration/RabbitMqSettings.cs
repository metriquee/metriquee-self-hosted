namespace Metriquee.Shared.Configuration;

public sealed class RabbitMqSettings
{
    public const string SectionName = "RabbitMQ";

    // Telemetry batches: the ingest API publishes to this fanout exchange, the worker drains the queue.
    public const string ExchangeName = "batch-log-received";
    public const string QueueName = "batch-logs";
    public const string DeadLetterQueueName = "batch-logs.dlq";

    // Durable fanout used by alerting (M5): detectors / the evaluator publish AlertTriggered here and the
    // worker's delivery consumer drains it. Decoupling detection from delivery keeps ingestion fast and
    // gives the delivery side independent retry/poison handling.
    public const string AlertsExchangeName = "alerts";
    public const string AlertsQueueName = "alert-deliveries";
    public const string AlertsDeadLetterQueueName = "alerts.dlq";

    // Messages the worker failed DeliveryLimit times (or could not parse) are routed here, to the DLQ whose
    // name is the routing key.
    public const string DeadLetterExchangeName = "metriquee.dead-letter";

    /// <summary>
    ///     Deliveries a message gets before the broker moves it to the dead-letter queue (quorum queue
    ///     <c>x-delivery-limit</c>). Fixed: a queue's arguments cannot change once it exists.
    /// </summary>
    public const int DeliveryLimit = 5;

    // Classic queues from before quorum queues. The worker moves what is left in them and deletes them.
    public const string LegacyQueueName = "batch-log-received";
    public const string LegacyAlertsQueueName = "alerts";

    // Durable fanout the query API publishes AppRegistryChanged to whenever an app or ingest key is
    // created or removed. Every ingest API / worker instance binds its own temporary queue so each one
    // refreshes its key cache at once (no 401s for a freshly created app, no grace period for a deleted one).
    public const string AppRegistryExchangeName = "app-registry";

    public required string Host { get; init; }
    public int Port { get; init; } = 5672;
    public required string Username { get; init; }
    public required string Password { get; init; }
    public string VirtualHost { get; init; } = "/";

    /// <summary>Delay before a failed message goes back to the queue, to avoid a tight redelivery loop.</summary>
    public int RetryDelayMs { get; init; } = 1000;
}
