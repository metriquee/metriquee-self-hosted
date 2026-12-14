using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Diagnostics;
using Metriquee.Shared.Hosting;
using Metriquee.Shared.Jobs;
using Metriquee.Shared.Services;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

/// <summary>Where the System status page finds the other services on the stack's Docker network.</summary>
public sealed class SystemStatusSettings
{
    public const string SectionName = "SystemStatus";

    public string IngestHost { get; set; } = "ingest-api";

    /// <summary>Resolves to every worker replica's address.</summary>
    public string WorkerHost { get; set; } = "worker-service";

    public string DashboardUrl { get; set; } = "http://metriquee-dashboard:8080/";

    /// <summary>The services' own port, where <c>/health/ready</c> answers.</summary>
    public int ServicePort { get; set; } = 8080;
}

/// <summary>Component states, worst last.</summary>
public static class SystemLevels
{
    public const string Ok = "ok";
    public const string Unknown = "unknown";
    public const string Warning = "warning";
    public const string Critical = "critical";

    public static int Rank(string level) => level switch
    {
        Critical => 3,
        Warning => 2,
        Ok => 1,
        _ => 0
    };

    public static string Worst(IEnumerable<string> levels) =>
        levels.DefaultIfEmpty(Unknown).MaxBy(Rank) ?? Unknown;
}

public sealed record SystemStatusView(
    DateTimeOffset CheckedAt,
    string Status,
    IReadOnlyList<SystemProblem> Problems,
    IReadOnlyList<ServiceView> Services,
    MongoView Mongo,
    SearchView Elasticsearch,
    BrokerView RabbitMq,
    JobsView Jobs,
    HostView Host);

/// <summary>A component that is not ok. <c>Key</c> is stable (alerts are deduplicated by it).</summary>
public sealed record SystemProblem(string Key, string Component, string Status, string Message);

public sealed record ServiceView(string Name, string Status, IReadOnlyList<InstanceView> Instances, string? Message);

public sealed record InstanceView(
    string Instance,
    string Status,
    double? LatencyMs,
    string? Version,
    double? UptimeSeconds,
    double? CpuPercent,
    long? MemoryBytes,
    DateTimeOffset? LastProcessedAt,
    IReadOnlyList<string> FailingChecks,
    string? Message);

public sealed record MongoView(
    string Status,
    double? LatencyMs,
    string? Version,
    long? DataBytes,
    long? StorageBytes,
    long? Collections,
    long? Connections,
    long? ConnectionsAvailable,
    string? Message);

public sealed record SearchView(
    string Status,
    double? LatencyMs,
    string? ClusterStatus,
    int? Nodes,
    double? DiskPercent,
    long? DiskUsedBytes,
    long? DiskTotalBytes,
    int? Indices,
    long? IndexBytes,
    long? Documents,
    string? Message);

public sealed record BrokerView(string Status, IReadOnlyList<QueueView> Queues, string? Message);

public sealed record QueueView(string Queue, long Messages, long Consumers, bool DeadLetter);

public sealed record JobsView(
    string Status,
    IReadOnlyList<ScheduledTaskView> Scheduled,
    IReadOnlyList<JobTypeView> Jobs,
    long Active);

public sealed record ScheduledTaskView(
    string Name,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    bool? Succeeded,
    string? Summary);

public sealed record JobTypeView(string Type, DateTimeOffset? LastFinishedAt, string? LastStatus, string? LastError);

public sealed record HostView(string Status, HostNow? Now, IReadOnlyList<HostPoint> History, string? Message);

public sealed record HostNow(
    DateTimeOffset SampledAt,
    double CpuPercent,
    int CpuCount,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    long DiskUsedBytes,
    long DiskTotalBytes,
    double DiskPercent,
    double Load1,
    double Load5,
    double Load15,
    double UptimeSeconds);

/// <summary>One point of the 24-hour host history (5-minute averages): CPU, memory and disk in %.</summary>
public sealed record HostPoint(DateTimeOffset T, double Cpu, double Memory, double Disk, double Load1);

/// <summary>
///     The System status page: every Metriquee service and replica (readiness, version, uptime, CPU, memory),
///     MongoDB, Elasticsearch, RabbitMQ (queues, consumers, dead letters), background tasks and the host
///     server. All checks run in parallel with a 2-second limit each; the result is kept 10 seconds, so the
///     page polling and the worker's alert monitor never add load.
/// </summary>
public sealed class SystemStatusReads(
    IServiceProvider services,
    MongoCollections collections,
    RabbitMqConnection rabbit,
    IHttpClientFactory httpClients,
    HealthCheckService health,
    IOptions<SystemStatusSettings> options,
    TimeProvider time)
{
    public const string HttpClientName = "system-status";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HostSampleStale = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan HistoryBucket = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private SystemStatusView? _cached;

    public async Task<SystemStatusView> GetAsync(CancellationToken ct)
    {
        if (Fresh(_cached) is { } hit) return hit;
        await _gate.WaitAsync(ct);
        try
        {
            if (Fresh(_cached) is { } again) return again;
            // Not tied to one caller's request: the result is shared.
            return _cached = await BuildAsync(CancellationToken.None);
        }
        finally
        {
            _gate.Release();
        }
    }

    private SystemStatusView? Fresh(SystemStatusView? view) =>
        view is not null && time.GetUtcNow() - view.CheckedAt < CacheFor ? view : null;

    private async Task<SystemStatusView> BuildAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var ingest = ServiceAsync("ingest-api", [settings.IngestHost], ct);
        var query = SelfAsync(ct);
        var workers = WorkersAsync(settings.WorkerHost, ct);
        var dashboard = DashboardAsync(settings.DashboardUrl, ct);
        var mongo = Guard(MongoAsync, e => new MongoView(SystemLevels.Critical, null, null, null, null, null, null, null, e), ct);
        var search = Guard(SearchAsync, e => new SearchView(SystemLevels.Critical, null, null, null, null, null, null, null, null, null, e), ct);
        var broker = Guard(BrokerAsync, e => new BrokerView(SystemLevels.Critical, [], e), ct);
        var jobs = Guard(JobsAsync, e => new JobsView(SystemLevels.Unknown, [], [], 0), ct);
        var host = Guard(HostAsync, e => new HostView(SystemLevels.Unknown, null, [], e), ct);
        await Task.WhenAll(ingest, query, workers, dashboard, mongo, search, broker, jobs, host);

        IReadOnlyList<ServiceView> serviceViews = [ingest.Result, query.Result, workers.Result, dashboard.Result];
        var problems = new List<SystemProblem>();
        foreach (var s in serviceViews)
            Problem(problems, $"service:{s.Name}", s.Name, s.Status, s.Message ?? InstancesMessage(s));
        Problem(problems, "mongo", "MongoDB", mongo.Result.Status, mongo.Result.Message);
        Problem(problems, "elasticsearch", "Elasticsearch", search.Result.Status, search.Result.Message);
        Problem(problems, "rabbitmq", "RabbitMQ", broker.Result.Status, broker.Result.Message);
        Problem(problems, "jobs", "Background tasks", jobs.Result.Status, "A background task failed.");
        Problem(problems, "host-disk", "Host disk", host.Result.Status, host.Result.Message);

        var all = serviceViews.Select(s => s.Status)
            .Concat([mongo.Result.Status, search.Result.Status, broker.Result.Status, jobs.Result.Status, host.Result.Status]);
        return new SystemStatusView(time.GetUtcNow(), SystemLevels.Worst(all), problems, serviceViews,
            mongo.Result, search.Result, broker.Result, jobs.Result, host.Result);
    }

    private static void Problem(List<SystemProblem> problems, string key, string component, string status, string? message)
    {
        if (SystemLevels.Rank(status) >= SystemLevels.Rank(SystemLevels.Warning))
            problems.Add(new SystemProblem(key, component, status, message ?? status));
    }

    private static string? InstancesMessage(ServiceView s) =>
        s.Instances.FirstOrDefault(i => i.Status != SystemLevels.Ok) is { } bad
            ? bad.Message ?? (bad.FailingChecks.Count > 0 ? $"Not ready: {string.Join(", ", bad.FailingChecks)}" : null)
            : null;

    // ---------------- Services ----------------

    private async Task<ServiceView> ServiceAsync(string name, IReadOnlyList<string> hosts, CancellationToken ct)
    {
        var instances = await Task.WhenAll(hosts.Select(h => InstanceAsync(h, ct)));
        var status = instances.Length == 0
            ? SystemLevels.Critical
            : instances.All(i => i.Status == SystemLevels.Critical)
                ? SystemLevels.Critical
                : SystemLevels.Worst(instances.Select(i => i.Status == SystemLevels.Critical ? SystemLevels.Warning : i.Status));
        return new ServiceView(name, status, instances, instances.Length == 0 ? "No instance found." : null);
    }

    private async Task<ServiceView> WorkersAsync(string host, CancellationToken ct)
    {
        IPAddress[] addresses;
        try
        {
            using var cts = Timeout(ct);
            addresses = await Dns.GetHostAddressesAsync(host, cts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new ServiceView("worker-service", SystemLevels.Critical, [], $"No worker found ({host}): {Reason(ex)}");
        }

        return await ServiceAsync("worker-service", addresses.Select(a => a.ToString()).Order().ToList(), ct);
    }

    /// <summary>One service process: readiness on its service port, details from <c>/status</c> on the internal port.</summary>
    private async Task<InstanceView> InstanceAsync(string host, CancellationToken ct)
    {
        var http = httpClients.CreateClient(HttpClientName);
        var readyTask = TimedAsync(async token =>
            await http.GetAsync($"http://{host}:{options.Value.ServicePort}{HealthEndpoints.ReadyPath}", token), ct);
        var statusTask = TimedAsync(async token =>
            await http.GetFromJsonAsync<ServiceStatusReport>(
                $"http://{host}:{InternalPort()}{ServiceStatus.Path}", JsonWeb, token), ct);
        await Task.WhenAll(readyTask, statusTask);

        var (ready, latency, readyError) = readyTask.Result;
        var report = statusTask.Result.Value;
        if (ready is null)
            return new InstanceView(report?.Instance ?? host, SystemLevels.Critical, null, report?.Version,
                report?.UptimeSeconds, report?.CpuPercent, report?.MemoryBytes, report?.LastProcessedAt, [],
                $"Not reachable: {readyError}");

        using (ready)
        {
            var failing = await FailingChecksAsync(ready, ct);
            var status = ready.IsSuccessStatusCode ? SystemLevels.Ok : SystemLevels.Warning;
            return new InstanceView(report?.Instance ?? host, status, latency, report?.Version, report?.UptimeSeconds,
                report?.CpuPercent, report?.MemoryBytes, report?.LastProcessedAt, failing, null);
        }
    }

    private async Task<ServiceView> SelfAsync(CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var report = ServiceStatus.Build(services);
        string status;
        IReadOnlyList<string> failing;
        try
        {
            using var cts = Timeout(ct);
            var result = await health.CheckHealthAsync(cts.Token);
            status = result.Status == HealthStatus.Healthy ? SystemLevels.Ok : SystemLevels.Warning;
            failing = result.Entries.Where(e => e.Value.Status != HealthStatus.Healthy).Select(e => e.Key).ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            status = SystemLevels.Warning;
            failing = ["timeout"];
        }

        var instance = new InstanceView(report.Instance, status, Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            report.Version, report.UptimeSeconds, report.CpuPercent, report.MemoryBytes, report.LastProcessedAt,
            failing, null);
        return new ServiceView("query-api", status, [instance], null);
    }

    private async Task<ServiceView> DashboardAsync(string url, CancellationToken ct)
    {
        var http = httpClients.CreateClient(HttpClientName);
        var (response, latency, error) = await TimedAsync(token => http.GetAsync(url, token), ct);
        using (response)
        {
            var status = response is { IsSuccessStatusCode: true } ? SystemLevels.Ok : SystemLevels.Critical;
            var message = response is null ? $"Not reachable: {error}"
                : response.IsSuccessStatusCode ? null : $"HTTP {(int)response.StatusCode}";
            var instance = new InstanceView(new Uri(url).Host, status, response is null ? null : latency, null, null,
                null, null, null, [], message);
            return new ServiceView("dashboard", status, [instance], message);
        }
    }

    private static async Task<IReadOnlyList<string>> FailingChecksAsync(HttpResponseMessage ready, CancellationToken ct)
    {
        if (ready.IsSuccessStatusCode) return [];
        try
        {
            using var doc = JsonDocument.Parse(await ready.Content.ReadAsStringAsync(ct));
            return doc.RootElement.GetProperty("checks").EnumerateObject()
                .Where(c => c.Value.GetProperty("status").GetString() != nameof(HealthStatus.Healthy))
                .Select(c => c.Name).ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return [$"HTTP {(int)ready.StatusCode}"];
        }
    }

    // ---------------- Dependencies ----------------

    private async Task<MongoView> MongoAsync(CancellationToken ct)
    {
        var db = collections.Database;
        var started = Stopwatch.GetTimestamp();
        await db.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: ct);
        var latency = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        var stats = await db.RunCommandAsync<BsonDocument>(new BsonDocument("dbStats", 1), cancellationToken: ct);
        string? version = null;
        long? connections = null, available = null;
        try
        {
            var server = await db.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(
                new BsonDocument { { "serverStatus", 1 }, { "metrics", 0 }, { "locks", 0 }, { "wiredTiger", 0 } },
                cancellationToken: ct);
            version = server.GetValue("version", BsonNull.Value).IsString ? server["version"].AsString : null;
            if (server.TryGetValue("connections", out var c) && c.IsBsonDocument)
            {
                connections = c["current"].ToInt64();
                available = c["available"].ToInt64();
            }
        }
        catch (MongoCommandException)
        {
            // The account may not be allowed serverStatus; the rest still shows.
        }

        return new MongoView(SystemLevels.Ok, latency, version, Long(stats, "dataSize"), Long(stats, "storageSize"),
            Long(stats, "collections"), connections, available, null);
    }

    private async Task<SearchView> SearchAsync(CancellationToken ct)
    {
        var http = httpClients.CreateClient(ElasticSearchModule.HttpClientName);
        var started = Stopwatch.GetTimestamp();
        using var healthDoc = await JsonAsync(http, "_cluster/health", ct);
        var latency = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var cluster = healthDoc.RootElement.GetProperty("status").GetString();
        var nodes = healthDoc.RootElement.GetProperty("number_of_nodes").GetInt32();

        using var allocation = await JsonAsync(http, "_cat/allocation?format=json&bytes=b", ct);
        double? diskPercent = null;
        long? diskUsed = null, diskTotal = null;
        foreach (var node in allocation.RootElement.EnumerateArray())
        {
            if (CatLong(node, "disk.used") is not { } used || CatLong(node, "disk.total") is not { } total || total == 0)
                continue;
            var percent = used * 100.0 / total;
            if (diskPercent is null || percent > diskPercent)
                (diskPercent, diskUsed, diskTotal) = (Math.Round(percent, 1), used, total);
        }

        using var indices = await JsonAsync(http,
            "_cat/indices/log-events*,.ds-log-events*?format=json&bytes=b&expand_wildcards=all", ct);
        var list = indices.RootElement.EnumerateArray().ToList();
        var bytes = list.Sum(i => CatLong(i, "store.size") ?? 0);
        var docs = list.Sum(i => CatLong(i, "docs.count") ?? 0);

        var (status, message) = cluster switch
        {
            "red" => (SystemLevels.Critical, "Cluster status red: some data is unavailable."),
            "yellow" => (SystemLevels.Warning, "Cluster status yellow: some replicas are not allocated."),
            _ when diskPercent >= HostSamples.DiskCriticalPercent =>
                (SystemLevels.Warning, $"Data disk {diskPercent:0}% full: Elasticsearch stops writing new data."),
            _ => (SystemLevels.Ok, (string?)null)
        };
        return new SearchView(status, latency, cluster, nodes, diskPercent, diskUsed, diskTotal, list.Count, bytes,
            docs, message);
    }

    private async Task<BrokerView> BrokerAsync(CancellationToken ct)
    {
        if (rabbit is not { IsConnected: true, Current: { } connection })
            return new BrokerView(SystemLevels.Critical, [], "Not connected to RabbitMQ.");

        var queues = new List<QueueView>();
        foreach (var work in RabbitMqTopology.WorkQueues)
        {
            var (messages, consumers) = await RabbitMqTopology.QueueStatsAsync(connection, work.Queue, ct);
            queues.Add(new QueueView(work.Queue, messages, consumers, false));
            var (dead, _) = await RabbitMqTopology.QueueStatsAsync(connection, work.DeadLetterQueue, ct);
            queues.Add(new QueueView(work.DeadLetterQueue, dead, 0, true));
        }

        var noConsumer = queues.FirstOrDefault(q => !q.DeadLetter && q.Consumers == 0);
        var deadLetters = queues.Where(q => q.DeadLetter).Sum(q => q.Messages);
        var (status, message) = noConsumer is not null
            ? (SystemLevels.Warning, $"No worker consumes {noConsumer.Queue}.")
            : deadLetters > 0
                ? (SystemLevels.Warning,
                    $"{deadLetters} {(deadLetters == 1 ? "message" : "messages")} in dead-letter queues.")
                : (SystemLevels.Ok, (string?)null);
        return new BrokerView(status, queues, message);
    }

    private async Task<JobsView> JobsAsync(CancellationToken ct)
    {
        var db = collections.Database;
        var scheduled = (await new ScheduledRunStore(db).AllAsync(ct))
            .OrderBy(r => r.Name)
            .Select(r => new ScheduledTaskView(r.Name, Utc(r.StartedAt), Utc(r.FinishedAt), r.Succeeded, r.Summary))
            .ToList();

        var jobs = db.GetCollection<JobDocument>(JobStore.CollectionName);
        var types = new List<JobTypeView>();
        foreach (var type in new[] { JobTypes.RetentionApply, JobTypes.AppDelete })
        {
            var last = await jobs.Find(j => j.Type == type && j.FinishedAt != null)
                .SortByDescending(j => j.FinishedAt).Limit(1).FirstOrDefaultAsync(ct);
            types.Add(new JobTypeView(type, Utc(last?.FinishedAt), last?.Status, last?.Error));
        }

        var active = await jobs.CountDocumentsAsync(
            j => j.Status == JobStatuses.Queued || j.Status == JobStatuses.Running, cancellationToken: ct);

        var dayAgo = time.GetUtcNow().AddDays(-1);
        var failed = scheduled.Any(s => s.Succeeded == false)
                     || types.Any(t => t.LastStatus == JobStatuses.Failed && t.LastFinishedAt > dayAgo);
        return new JobsView(failed ? SystemLevels.Warning : SystemLevels.Ok, scheduled, types, active);
    }

    private async Task<HostView> HostAsync(CancellationToken ct)
    {
        var since = time.GetUtcNow().UtcDateTime - HostSamples.Keep;
        var samples = await collections.Database.GetCollection<HostSampleDocument>(HostSamples.Collection)
            .Find(s => s.Timestamp >= since).SortBy(s => s.Timestamp).ToListAsync(ct);
        if (samples.Count == 0)
            return new HostView(SystemLevels.Unknown, null, [],
                "No host data: mount the host's /proc and / into the worker (see the deployment guide).");

        var last = samples[^1];
        var diskPercent = last.DiskTotalBytes > 0 ? Math.Round(last.DiskUsedBytes * 100.0 / last.DiskTotalBytes, 1) : 0;
        var now = new HostNow(Utc(last.Timestamp)!.Value, last.CpuPercent, last.CpuCount, last.MemoryUsedBytes,
            last.MemoryTotalBytes, last.DiskUsedBytes, last.DiskTotalBytes, diskPercent, last.Load1, last.Load5,
            last.Load15, last.UptimeSeconds);

        var stale = time.GetUtcNow() - now.SampledAt > HostSampleStale;
        var (status, message) = stale
            ? (SystemLevels.Unknown, $"No host reading since {now.SampledAt:u}: is a worker running?")
            : diskPercent >= HostSamples.DiskCriticalPercent
                ? (SystemLevels.Critical, $"Host disk {diskPercent:0}% full.")
                : diskPercent >= HostSamples.DiskWarningPercent
                    ? (SystemLevels.Warning, $"Host disk {diskPercent:0}% full.")
                    : (SystemLevels.Ok, (string?)null);
        return new HostView(status, now, History(samples), message);
    }

    /// <summary>5-minute averages, so 24 hours is at most 288 points.</summary>
    private static List<HostPoint> History(List<HostSampleDocument> samples) =>
        samples.GroupBy(s => new DateTime(s.Timestamp.Ticks - s.Timestamp.Ticks % HistoryBucket.Ticks, DateTimeKind.Utc))
            .Select(g => new HostPoint(
                new DateTimeOffset(g.Key, TimeSpan.Zero),
                Math.Round(g.Average(s => s.CpuPercent), 1),
                Math.Round(g.Average(s => Percent(s.MemoryUsedBytes, s.MemoryTotalBytes)), 1),
                Math.Round(g.Average(s => Percent(s.DiskUsedBytes, s.DiskTotalBytes)), 1),
                Math.Round(g.Average(s => s.Load1), 2)))
            .ToList();

    // ---------------- Helpers ----------------

    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);

    private int InternalPort() =>
        services.GetRequiredService<IConfiguration>().GetValue(PlatformMetrics.PortKey, PlatformMetrics.DefaultPort);

    private static CancellationTokenSource Timeout(CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(CheckTimeout);
        return cts;
    }

    /// <summary>Runs one check with the 2-second limit; returns its result (or null and why it failed) and its time.</summary>
    private static async Task<(T? Value, double LatencyMs, string? Error)> TimedAsync<T>(
        Func<CancellationToken, Task<T>> check, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var cts = Timeout(ct);
            var value = await check(cts.Token);
            return (value, Stopwatch.GetElapsedTime(started).TotalMilliseconds, null);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (default, Stopwatch.GetElapsedTime(started).TotalMilliseconds, Reason(ex));
        }
    }

    private static async Task<T> Guard<T>(Func<CancellationToken, Task<T>> check, Func<string, T> failed,
        CancellationToken ct)
    {
        var (value, _, error) = await TimedAsync(check, ct);
        return value ?? failed(error ?? "No answer.");
    }

    private static string Reason(Exception ex) => ex switch
    {
        OperationCanceledException or TimeoutException => $"no answer within {CheckTimeout.TotalSeconds:0} s",
        HttpRequestException { StatusCode: { } code } => $"HTTP {(int)code}",
        _ => ex.GetBaseException().Message
    };

    private static async Task<JsonDocument> JsonAsync(HttpClient http, string path, CancellationToken ct)
    {
        using var response = await http.GetAsync(path, ct);
        response.EnsureSuccessStatusCode();
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
    }

    private static long? CatLong(JsonElement row, string name) =>
        row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var n)
            ? n
            : null;

    private static long? Long(BsonDocument doc, string name) =>
        doc.TryGetValue(name, out var v) && v.IsNumeric ? v.ToInt64() : null;

    private static double Percent(long used, long total) => total > 0 ? used * 100.0 / total : 0;

    private static DateTimeOffset? Utc(DateTime? value) =>
        value is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;
}
