using System.Net;
using System.Text;
using Metriquee.Shared.Alerting;
using Metriquee.Shared.Diagnostics;
using Metriquee.WorkerService.Alerting;
using Metriquee.WorkerService.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Metriquee.WorkerService.Tests;

public sealed class HostProcTests
{
    private const string Stat = """
        cpu  1000 50 500 8000 200 10 20 30 0 0
        cpu0 500 25 250 4000 100 5 10 15 0 0
        cpu1 500 25 250 4000 100 5 10 15 0 0
        intr 12345
        """;

    [Fact]
    public void The_host_proc_files_give_cpu_memory_load_and_uptime()
    {
        var proc = Directory.CreateTempSubdirectory("proc").FullName;
        File.WriteAllText(Path.Combine(proc, "stat"), Stat);
        File.WriteAllText(Path.Combine(proc, "meminfo"),
            "MemTotal:        8000000 kB\nMemFree:         1000000 kB\nMemAvailable:    6000000 kB\n");
        File.WriteAllText(Path.Combine(proc, "loadavg"), "0.52 0.40 0.31 2/345 6789\n");
        File.WriteAllText(Path.Combine(proc, "uptime"), "86400.25 170000.00\n");

        var first = HostProc.Read(proc);
        Assert.Equal(2, first.CpuCount);
        Assert.Equal(9810, first.CpuTotalTicks);
        Assert.Equal(9810 - 8000 - 200, first.CpuBusyTicks);
        Assert.Equal(8_000_000L * 1024, first.MemoryTotalBytes);
        Assert.Equal(6_000_000L * 1024, first.MemoryAvailableBytes);
        Assert.Equal((0.52, 0.40, 0.31), (first.Load1, first.Load5, first.Load15));
        Assert.Equal(86400.25, first.UptimeSeconds);

        // 100 more ticks, 25 of them busy.
        File.WriteAllText(Path.Combine(proc, "stat"), Stat.Replace("cpu  1000 50 500 8000", "cpu  1025 50 500 8075"));
        var second = HostProc.Read(proc);
        Assert.Equal(25, HostProc.CpuPercent(first, second));

        var at = new DateTime(2026, 12, 14, 10, 0, 47, DateTimeKind.Utc);
        var sample = HostSampler.Sample(first, second, new DriveInfo(proc), at);
        Assert.Equal(new DateTime(2026, 12, 14, 10, 0, 30, DateTimeKind.Utc), sample.Timestamp);
        Assert.Equal(2_000_000L * 1024, sample.MemoryUsedBytes);
        Assert.True(sample.DiskTotalBytes > 0 && sample.DiskUsedBytes <= sample.DiskTotalBytes);
        Assert.Equal(sample.Timestamp + HostSamples.Keep, sample.ExpireAt);
    }
}

[Collection(WorkerCollection.Name)]
public sealed class PlatformAlertTests(WorkerFixture fixture)
{
    [SkippableFact]
    public async Task Platform_rules_alert_on_a_lasting_outage_and_a_full_disk_and_recover()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        var status = new StatusHandler();
        var published = new CapturingPublisher();
        await using var factory = new WorkerFactory(fixture, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IAlertPublisher>(published));
            services.AddHttpClient(PlatformAlertMonitor.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => status);
        });
        var rule = await factory.Services.GetRequiredService<AlertRuleStore>().CreateAsync(new AlertRuleDocument
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Metriquee down",
            ConditionType = AlertConditions.Platform,
            Severity = AlertSeverities.Critical,
            CooldownSeconds = 3600
        }, CancellationToken.None);
        var monitor = factory.Services.GetServices<IHostedService>().OfType<PlatformAlertMonitor>().Single();

        // MongoDB just went down (alerts after 2 minutes); the host disk is full (alerts at once).
        status.Body = """
            {"problems":[
              {"key":"mongo","component":"MongoDB","status":"critical","message":"No answer within 2 s"},
              {"key":"host-disk","component":"Host disk","status":"critical","message":"Host disk 93% full."},
              {"key":"rabbitmq","component":"RabbitMQ","status":"warning","message":"1 dead letter"}]}
            """;
        await monitor.CheckAsync(CancellationToken.None);
        var fired = Assert.Single(published.Alerts);
        Assert.Equal((rule.Id, false, "Host disk: Host disk 93% full."), (fired.RuleId, fired.IsRecovery, fired.Summary));
        Assert.Equal("/system", fired.DeepLink);

        // Still full: within the cooldown, nothing new.
        await monitor.CheckAsync(CancellationToken.None);
        Assert.Single(published.Alerts);

        // All fine again: the disk alert recovers; MongoDB never alerted, so it sends nothing.
        status.Body = """{"problems":[]}""";
        await monitor.CheckAsync(CancellationToken.None);
        Assert.Equal(2, published.Alerts.Count);
        Assert.True(published.Alerts[1].IsRecovery);
        Assert.Equal("Host disk recovered", published.Alerts[1].Summary);

        // The Query API itself not answering is reported as query-api down (after the same 2 minutes).
        status.Fail = true;
        await monitor.CheckAsync(CancellationToken.None);
        Assert.Equal(2, published.Alerts.Count);
    }

    private sealed class StatusHandler : HttpMessageHandler
    {
        public string Body { get; set; } = "{}";
        public bool Fail { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Fail
                ? throw new HttpRequestException("Connection refused")
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(Body, Encoding.UTF8, "application/json")
                });
    }

    private sealed class CapturingPublisher : IAlertPublisher
    {
        public List<AlertTriggered> Alerts { get; } = [];

        public Task PublishAsync(AlertTriggered message, CancellationToken ct = default)
        {
            lock (Alerts) Alerts.Add(message);
            return Task.CompletedTask;
        }
    }
}
