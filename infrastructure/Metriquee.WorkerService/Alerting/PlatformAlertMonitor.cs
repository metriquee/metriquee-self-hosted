using System.Net.Http.Json;
using System.Text.Json;
using Metriquee.Shared.Alerting;
using Microsoft.Extensions.Options;

namespace Metriquee.WorkerService.Alerting;

public sealed class PlatformMonitorSettings
{
    public const string SectionName = "PlatformMonitor";

    /// <summary>The Query API's System status on its internal port.</summary>
    public string StatusUrl { get; set; } = "http://query-api:9090/status/system";

    public int IntervalSeconds { get; set; } = 30;

    /// <summary>How long a component stays down before it alerts (the host disk alerts at once).</summary>
    public int GraceSeconds { get; set; } = 120;
}

/// <summary>
///     Alerts on Metriquee itself through the existing channels: every 30 s it reads System status and, for
///     each enabled <c>platform</c> rule, fires when a component (a service, MongoDB, Elasticsearch, RabbitMQ)
///     has been critical for over 2 minutes or the host disk passes 90%, and sends a recovery message once it
///     is back. When the Query API itself does not answer, that is the alert. Several worker replicas may run
///     this; <see cref="AlertSink" />'s shared state sends each alert once.
/// </summary>
public sealed class PlatformAlertMonitor(
    IHttpClientFactory httpClients,
    AlertRuleStore rules,
    AlertSink sink,
    IOptions<PlatformMonitorSettings> options,
    TimeProvider time,
    ILogger<PlatformAlertMonitor> logger) : BackgroundService
{
    public const string HttpClientName = "platform-monitor";
    public const string HostDiskKey = "host-disk";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Critical components and since when, as this worker saw them.
    private readonly Dictionary<string, (DateTimeOffset Since, PlatformProblem Problem)> _critical = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(10, options.Value.IntervalSeconds)));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                try
                {
                    await CheckAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Platform alert check failed: {Reason}", ex.Message);
                }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public async Task CheckAsync(CancellationToken ct)
    {
        var platformRules = (await rules.ListAsync(ct))
            .Where(r => r.Enabled && r.ConditionType == AlertConditions.Platform).ToList();
        if (platformRules.Count == 0)
        {
            _critical.Clear();
            return;
        }

        var now = time.GetUtcNow();
        var current = (await CriticalProblemsAsync(ct)).ToDictionary(p => p.Key);
        foreach (var problem in current.Values)
            _critical[problem.Key] = _critical.TryGetValue(problem.Key, out var seen)
                ? (seen.Since, problem)
                : (now, problem);

        var grace = TimeSpan.FromSeconds(options.Value.GraceSeconds);
        foreach (var (key, (since, problem)) in _critical.ToList())
        {
            if (!current.ContainsKey(key))
            {
                _critical.Remove(key);
                foreach (var rule in platformRules)
                    await sink.RecoverAsync(rule, DedupeKey(rule, key), AlertRuleDocument.GlobalAppId, "Metriquee",
                        null, $"{problem.Component} recovered", "ok", "/system", ct);
                continue;
            }

            if (key != HostDiskKey && now - since < grace) continue;
            foreach (var rule in platformRules)
                await sink.FireAsync(rule, DedupeKey(rule, key), AlertRuleDocument.GlobalAppId, "Metriquee", null,
                    $"{problem.Component}: {problem.Message}", problem.Message, "/system", ct);
        }
    }

    private async Task<IReadOnlyList<PlatformProblem>> CriticalProblemsAsync(CancellationToken ct)
    {
        try
        {
            var http = httpClients.CreateClient(HttpClientName);
            var status = await http.GetFromJsonAsync<PlatformStatus>(options.Value.StatusUrl, Json, ct);
            return status?.Problems.Where(p => p.Status == "critical").ToList() ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                       && !ct.IsCancellationRequested)
        {
            return [new PlatformProblem("service:query-api", "query-api", "critical", $"Not reachable: {ex.Message}")];
        }
    }

    private static string DedupeKey(AlertRuleDocument rule, string problemKey) => $"{rule.Id}:platform:{problemKey}";

    private sealed record PlatformStatus(List<PlatformProblem> Problems);
}

/// <summary>A System status problem as the Query API reports it.</summary>
public sealed record PlatformProblem(string Key, string Component, string Status, string Message);
