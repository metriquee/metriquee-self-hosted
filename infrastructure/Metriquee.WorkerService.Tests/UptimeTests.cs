using Metriquee.Shared.Alerting;
using Metriquee.Shared.Uptime;
using Metriquee.WorkerService.Alerting;
using Metriquee.WorkerService.Uptime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Tests;

public sealed class UptimeJudgeTests
{
    private static readonly UptimeCheckDocument Check = new()
    {
        Url = "https://example.test", Keyword = "ok", MaxLatencyMs = 500, ExpectedStatusMin = 200, ExpectedStatusMax = 299
    };

    [Fact]
    public void A_run_passes_only_with_an_expected_status_the_keyword_and_in_time()
    {
        Assert.Null(UptimeJudge.Failure(Check, new ProbeResponse(200, "all ok", 120, null, null)));
        Assert.Equal("Status 503 (expected 200–299)", UptimeJudge.Failure(Check, new ProbeResponse(503, "ok", 120, null, null)));
        Assert.Equal("Keyword \"ok\" not found", UptimeJudge.Failure(Check, new ProbeResponse(200, "OK", 120, null, null)));
        Assert.Equal("Slow: 900 ms (limit 500 ms)", UptimeJudge.Failure(Check, new ProbeResponse(200, "ok", 900, null, null)));
        Assert.Equal("No response within 10 s",
            UptimeJudge.Failure(Check, new ProbeResponse(null, null, 10000, null, "No response within 10 s")));
    }
}

[Collection(WorkerCollection.Name)]
public sealed class UptimeRunTests(WorkerFixture fixture)
{
    [SkippableFact]
    public async Task A_check_records_runs_opens_and_closes_outages_and_alerts_on_down_up_and_tls_expiry()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        var http = new ScriptedHttp();
        var published = new List<AlertTriggered>();
        await using var factory = new WorkerFactory(fixture, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IAlertPublisher>(new Capture(published)));
            services.Replace(ServiceDescriptor.Singleton<IUptimeHttp>(http));
        });
        var store = factory.Services.GetRequiredService<UptimeStore>();
        var runner = factory.Services.GetRequiredService<UptimeCheckService>();
        runner.RetryDelay = TimeSpan.Zero;
        var appId = "uptime-" + Guid.NewGuid().ToString("N")[..8];

        var rules = factory.Services.GetRequiredService<AlertRuleStore>();
        var down = await rules.CreateAsync(new AlertRuleDocument
        {
            Id = Guid.NewGuid().ToString("N"), AppId = appId, Name = "Site down",
            ConditionType = AlertConditions.UptimeDown, CooldownSeconds = 0
        }, CancellationToken.None);
        var tls = await rules.CreateAsync(new AlertRuleDocument
        {
            Id = Guid.NewGuid().ToString("N"), AppId = appId, Name = "Certificate",
            ConditionType = AlertConditions.TlsExpiring, Threshold = 14, CooldownSeconds = 3600
        }, CancellationToken.None);

        // Disabled, so the background runner leaves it to this test.
        var check = new UptimeCheckDocument
        {
            Id = Guid.NewGuid().ToString("N"), AppId = appId, Name = "Home", Url = "https://shop.test/", Enabled = false
        };
        await store.CreateAsync(check, CancellationToken.None);
        async Task<UptimeCheckDocument> Run()
        {
            var current = await store.GetAsync(appId, check.Id, CancellationToken.None);
            await runner.RunAsync(current!, CancellationToken.None);
            return (await store.GetAsync(appId, check.Id, CancellationToken.None))!;
        }

        var cert = DateTime.UtcNow.AddDays(60);
        http.Next(new ProbeResponse(200, null, 80, cert, null));
        var state = await Run();
        Assert.Equal(UptimeStatus.Up, state.Status);
        Assert.Equal(cert, state.CertExpiresAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Empty(published);

        // A failure that the retry confirms: down, an outage opens, the rule fires.
        http.Next(new ProbeResponse(502, null, 40, cert, null), new ProbeResponse(502, null, 40, cert, null));
        state = await Run();
        Assert.Equal((UptimeStatus.Down, "Status 502 (expected 200–399)"), (state.Status, state.LastError));
        var fired = Assert.Single(published);
        Assert.Equal((down.Id, false), (fired.RuleId, fired.IsRecovery));
        Assert.Equal($"/apps/{appId}/uptime", fired.DeepLink);

        // A failure the retry does not confirm counts as up.
        http.Next(new ProbeResponse(null, null, 10, null, "Connection refused"), new ProbeResponse(200, null, 70, cert, null));
        state = await Run();
        Assert.Equal(UptimeStatus.Up, state.Status);
        Assert.Equal(2, published.Count);
        Assert.True(published[1].IsRecovery);

        var outage = await store.OutageCollection.Find(o => o.CheckId == check.Id).SingleAsync();
        Assert.NotNull(outage.EndedAt);
        Assert.Equal("Status 502 (expected 200–399)", outage.Reason);
        Assert.Equal(3, await store.ResultCollection.CountDocumentsAsync(r => r.CheckId == check.Id));
        var uptime = await store.UptimePercentAsync(appId, DateTime.UtcNow.AddHours(-1), CancellationToken.None);
        Assert.Equal((66.667, 3L), uptime[check.Id]);

        // A certificate 5 days from expiry fires the TLS rule.
        http.Next(new ProbeResponse(200, null, 70, DateTime.UtcNow.AddDays(5), null));
        await Run();
        Assert.Contains(published, a => a.RuleId == tls.Id && !a.IsRecovery);
    }

    private sealed class ScriptedHttp : IUptimeHttp
    {
        private readonly Queue<ProbeResponse> _responses = new();

        public void Next(params ProbeResponse[] responses)
        {
            foreach (var r in responses) _responses.Enqueue(r);
        }

        public Task<ProbeResponse> SendAsync(UptimeCheckDocument check, CancellationToken ct) =>
            Task.FromResult(_responses.Dequeue());
    }

    private sealed class Capture(List<AlertTriggered> alerts) : IAlertPublisher
    {
        public Task PublishAsync(AlertTriggered message, CancellationToken ct = default)
        {
            lock (alerts) alerts.Add(message);
            return Task.CompletedTask;
        }
    }
}
