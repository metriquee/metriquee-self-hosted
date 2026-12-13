using System.Collections.Concurrent;
using Metriquee.Shared.Apps;

namespace Metriquee.IngestApi.Auth;

/// <summary>
///     Remembers when each ingest key was last accepted, in memory. <see cref="KeyUsageFlushService" />
///     writes the changes to the registry once a minute, so each key costs at most one Mongo write per
///     minute however busy it is.
/// </summary>
public sealed class KeyUsageTracker
{
    private readonly ConcurrentDictionary<IngestKeyRef, DateTime> _pending = new();

    public void Touch(IngestKeyRef key) => _pending[key] = DateTime.UtcNow;

    /// <summary>Puts back a use that could not be written, unless the key was used again since.</summary>
    public void Restore(IngestKeyRef key, DateTime usedAt) =>
        _pending.AddOrUpdate(key, usedAt, (_, current) => current > usedAt ? current : usedAt);

    /// <summary>Takes every recorded use since the last call.</summary>
    public IReadOnlyCollection<(IngestKeyRef Key, DateTime UsedAt)> Drain()
    {
        var drained = new List<(IngestKeyRef, DateTime)>();
        foreach (var key in _pending.Keys)
            if (_pending.TryRemove(key, out var usedAt))
                drained.Add((key, usedAt));
        return drained;
    }
}

/// <summary>Writes the recorded key usage to the registry every minute, and once more on shutdown.</summary>
public sealed class KeyUsageFlushService(
    KeyUsageTracker tracker, RegisteredAppStore store, ILogger<KeyUsageFlushService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await FlushAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Shutting down; StopAsync flushes what is left.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await FlushAsync(cancellationToken);
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        var usage = tracker.Drain();
        if (usage.Count == 0) return;

        try
        {
            await store.RecordKeyUsageAsync(usage, ct);
        }
        catch (Exception ex)
        {
            // Put them back so the next tick retries; a newer use of the same key wins.
            foreach (var (key, usedAt) in usage) tracker.Restore(key, usedAt);
            logger.LogWarning(ex, "Could not record ingest key usage; retrying next minute");
        }
    }
}
