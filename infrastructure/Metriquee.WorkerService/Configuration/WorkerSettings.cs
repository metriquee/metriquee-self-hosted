namespace Metriquee.WorkerService.Configuration;

/// <summary>How much a worker instance does at once (section <c>Worker</c>).</summary>
public sealed class WorkerSettings
{
    public const string SectionName = "Worker";

    /// <summary>
    ///     Telemetry batches processed in parallel (also the RabbitMQ prefetch). 0 or less: one per CPU core
    ///     the container sees. Set with <c>WORKER_CONCURRENCY</c> in <c>.env</c>.
    /// </summary>
    public int Concurrency { get; init; }

    public int EffectiveConcurrency => Concurrency > 0 ? Math.Min(Concurrency, 256) : Environment.ProcessorCount;
}
