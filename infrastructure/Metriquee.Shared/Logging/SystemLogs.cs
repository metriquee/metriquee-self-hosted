using System.Diagnostics;
using System.Threading.Channels;
using Metriquee.Shared.Apps;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.Shared.Logging;

/// <summary>One log entry of a platform service in <c>system_logs</c>, kept <see cref="SystemLogs.Days" /> days.</summary>
public sealed class SystemLogDocument
{
    [BsonId] public ObjectId Id { get; init; } = ObjectId.GenerateNewId();
    public DateTime Timestamp { get; init; }
    public required string Service { get; init; }

    /// <summary>The container (host name), so replicas of a scaled service can be told apart.</summary>
    public required string Instance { get; init; }

    public required string Level { get; init; }
    public required string Category { get; init; }
    public required string Message { get; init; }
    [BsonIgnoreIfNull] public string? ExceptionType { get; init; }

    /// <summary>The whole exception: type, message, stack trace and inner exceptions.</summary>
    [BsonIgnoreIfNull] public string? Exception { get; init; }

    [BsonIgnoreIfNull] public int? EventId { get; init; }
    [BsonIgnoreIfNull] public string? TraceId { get; init; }
    public DateTime ExpireAt { get; init; }
}

public static class SystemLogs
{
    public const string Collection = "system_logs";
    public const int Days = 7;
    public const string ProviderAlias = "SystemLogs";

    /// <summary>The service name of errors the dashboard reports from the browser.</summary>
    public const string Dashboard = "dashboard";
}

/// <summary>Entries waiting to be written. Bounded: when Mongo is unreachable the oldest are dropped.</summary>
public sealed class SystemLogQueue
{
    private const int Capacity = 10_000;

    internal Channel<SystemLogDocument> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<SystemLogDocument>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    /// <summary>Queues an entry that does not come from an <see cref="ILogger" />, such as a dashboard error.</summary>
    public void Write(SystemLogDocument entry) => Channel.Writer.TryWrite(entry);
}

/// <summary>
///     Sends the service's own log entries to <c>system_logs</c> next to the console. Levels follow the usual
///     logging configuration (<c>Information</c> and up by default; <c>Logging__SystemLogs__LogLevel__Default</c>
///     overrides it for this provider only). Entries are queued and written by <see cref="SystemLogWriter" />,
///     so logging never waits for Mongo.
/// </summary>
[ProviderAlias(SystemLogs.ProviderAlias)]
public sealed class SystemLogProvider(SystemLogQueue queue, PlatformService service) : ILoggerProvider
{
    // The writer's own failures stay on the console: logging them here could feed itself.
    private static readonly string WriterCategory = typeof(SystemLogWriter).FullName!;

    public ILogger CreateLogger(string categoryName) =>
        categoryName == WriterCategory ? NullLogger.Instance : new SystemLogger(categoryName, queue, service.Name);

    public void Dispose()
    {
    }

    private sealed class SystemLogger(string category, SystemLogQueue queue, string service) : ILogger
    {
        private static readonly string Instance = Environment.MachineName;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var now = DateTime.UtcNow;
            queue.Channel.Writer.TryWrite(new SystemLogDocument
            {
                Timestamp = now,
                Service = service,
                Instance = Instance,
                Level = logLevel.ToString(),
                Category = category,
                Message = formatter(state, exception),
                ExceptionType = exception?.GetType().FullName,
                Exception = exception?.ToString(),
                EventId = eventId.Id == 0 ? null : eventId.Id,
                TraceId = Activity.Current?.TraceId.ToHexString(),
                ExpireAt = now.AddDays(SystemLogs.Days)
            });
        }
    }
}

/// <summary>The platform service a process is (ingest-api, query-api, worker-service).</summary>
public sealed record PlatformService(string Name);

/// <summary>Writes queued entries to <c>system_logs</c> in batches, and creates its indexes (TTL included).</summary>
public sealed class SystemLogWriter(SystemLogQueue queue, RegisteredAppStore registry, ILogger<SystemLogWriter> logger)
    : BackgroundService
{
    private const int MaxBatch = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var collection = registry.Database.GetCollection<SystemLogDocument>(SystemLogs.Collection);
        await EnsureIndexesAsync(collection, stoppingToken);

        var reader = queue.Channel.Reader;
        var batch = new List<SystemLogDocument>(MaxBatch);
        try
        {
            while (await reader.WaitToReadAsync(stoppingToken))
            {
                while (batch.Count < MaxBatch && reader.TryRead(out var entry)) batch.Add(entry);
                try
                {
                    await collection.InsertManyAsync(batch, new InsertManyOptions { IsOrdered = false }, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("{Count} system log entries were not stored: {Reason}", batch.Count, ex.Message);
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }

                batch.Clear();
                // Collect what arrives in the next moment into one insert.
                await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task EnsureIndexesAsync(IMongoCollection<SystemLogDocument> collection, CancellationToken ct)
    {
        var keys = Builders<SystemLogDocument>.IndexKeys;
        for (var attempt = 1;; attempt++)
            try
            {
                await collection.Indexes.CreateManyAsync([
                    new CreateIndexModel<SystemLogDocument>(keys.Ascending(d => d.ExpireAt),
                        new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }),
                    new CreateIndexModel<SystemLogDocument>(keys.Descending(d => d.Timestamp)),
                    new CreateIndexModel<SystemLogDocument>(keys.Ascending(d => d.Service).Descending(d => d.Timestamp))
                ], ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException && attempt < 30)
            {
                logger.LogDebug("system_logs indexes not created yet: {Reason}", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
    }
}
