using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Diagnostics;
using Metriquee.Shared.Hosting;
using RabbitMQ.Client;

namespace Metriquee.IngestApi.Tests;

[Collection(IngestCollection.Name)]
public sealed class IngestApiTests(IngestFixture fixture)
{
    private const string KeyHeader = "X-Api-Key";

    private static string Batch(string appIdInBody = "someone-else") => JsonSerializer.Serialize(new
    {
        flushedAt = DateTimeOffset.UtcNow,
        appId = appIdInBody, // not part of the contract: the key alone names the app
        environment = "production",
        batchId = Guid.NewGuid(),
        sdk = new { name = "@metriquee/node", version = "0.1.0", language = "javascript" },
        httpEvents = new[]
        {
            new
            {
                id = Guid.NewGuid(), timestamp = DateTimeOffset.UtcNow, path = "/orders/42", route = "/orders/{id}",
                method = "GET", statusCode = 200, durationMs = 12.3,
                headers = new Dictionary<string, string[]>(), traceId = "trace-1"
            }
        }
    });

    private static async Task<HttpClient> ReadyClientAsync(IngestFactory factory)
    {
        var client = factory.CreateClient();
        // The broker connection is made in the background; publish only once it is there.
        for (var i = 0; i < 100; i++)
        {
            if ((await client.GetAsync(HealthEndpoints.ReadyPath)).IsSuccessStatusCode) return client;
            await Task.Delay(200);
        }

        throw new TimeoutException("The ingest API did not become ready.");
    }

    private static HttpRequestMessage Post(string? key, HttpContent content)
    {
        // Expect: 100-continue, so a request refused from its headers is answered before its body is sent.
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/logs") { Content = content };
        request.Headers.ExpectContinue = true;
        if (key is not null) request.Headers.Add(KeyHeader, key);
        return request;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static ByteArrayContent Gzip(byte[] raw)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.SmallestSize)) gzip.Write(raw);
        var content = new ByteArrayContent(buffer.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        return content;
    }

    private static string Db() => "ingest_" + Guid.NewGuid().ToString("N")[..12];

    [SkippableFact]
    public async Task A_batch_is_queued_under_the_app_of_its_key()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db());
        var client = await ReadyClientAsync(factory);
        var (appId, key) = await factory.RegisterAppAsync();

        var response = await client.SendAsync(Post(key, Json(Batch())));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        // 202 comes after the broker confirmed the message in the durable queue. Other tests' batches may
        // be queued too: take this app's.
        await using var connection = await fixture.ConnectRabbitAsync();
        await using var channel = await connection.CreateChannelAsync();
        BatchLogReceived? batch = null;
        while (batch is null && await channel.BasicGetAsync(RabbitMqSettings.QueueName, true) is { } message)
        {
            var received = JsonSerializer.Deserialize<BatchLogReceived>(message.Body.Span)!;
            if (received.AppId != appId) continue;
            Assert.Equal(DeliveryModes.Persistent, message.BasicProperties.DeliveryMode);
            batch = received;
        }

        Assert.NotNull(batch);
        Assert.Equal("production", batch.Environment);
        Assert.Equal(new SdkInfoDto { Name = "@metriquee/node", Version = "0.1.0", Language = "javascript" }, batch.Sdk);
        var http = Assert.Single(batch.HttpEvents);
        Assert.Equal("/orders/{id}", http.Route);
        Assert.Equal(12.3, http.DurationMs);
    }

    [SkippableFact]
    public async Task A_request_without_a_valid_key_is_refused_before_its_body_is_read()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db());
        var client = await ReadyClientAsync(factory);
        await factory.RegisterAppAsync();

        // Not JSON and far over the size limit: only the key is looked at.
        var junk = new ByteArrayContent(new byte[11 * 1024 * 1024]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Post("mq_wrong", junk))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Post(null, Json(Batch())))).StatusCode);
    }

    [SkippableFact]
    public async Task Gzip_is_accepted_and_bodies_over_10_MB_are_refused_also_after_decompression()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db());
        var client = await ReadyClientAsync(factory);
        var (_, key) = await factory.RegisterAppAsync();

        Assert.Equal(HttpStatusCode.Accepted,
            (await client.SendAsync(Post(key, Gzip(Encoding.UTF8.GetBytes(Batch()))))).StatusCode);

        var brotli = Json(Batch());
        brotli.Headers.ContentEncoding.Add("br");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.SendAsync(Post(key, brotli))).StatusCode);

        var tooLarge = new ByteArrayContent(new byte[10 * 1024 * 1024 + 1]);
        tooLarge.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.SendAsync(Post(key, tooLarge))).StatusCode);

        // A few KB of gzip that expand to 20 MB of valid JSON, so only the size can refuse it.
        var bomb = Gzip(Encoding.UTF8.GetBytes(
            $"{{\"flushedAt\":\"{DateTimeOffset.UtcNow:O}\",\"host\":\"{new string('a', 20 * 1024 * 1024)}\"}}"));
        Assert.True(bomb.Headers.ContentLength < 100_000);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.SendAsync(Post(key, bomb))).StatusCode);
    }

    [SkippableFact]
    public async Task Each_key_is_rate_limited_with_Retry_After()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db(), rateLimitPerSecond: 2);
        var client = await ReadyClientAsync(factory);
        var (_, key) = await factory.RegisterAppAsync();
        var (_, otherKey) = await factory.RegisterAppAsync("billing-api");

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++) statuses.Add((await client.SendAsync(Post(key, Json(Batch())))).StatusCode);
        Assert.Equal(2, statuses.Count(s => s == HttpStatusCode.Accepted));
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);

        var limited = await client.SendAsync(Post(key, Json(Batch())));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);

        // Another app's key has its own budget.
        Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(Post(otherKey, Json(Batch())))).StatusCode);
    }

    [SkippableFact]
    public async Task Metrics_are_served_only_on_the_internal_port()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db());
        var client = await ReadyClientAsync(factory);
        var (_, key) = await factory.RegisterAppAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(Post(key, Json(Batch())))).StatusCode);

        // The service port has no /metrics: nginx proxies to it.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(PlatformMetrics.Path)).StatusCode);

        var scrape = new HttpRequestMessage(HttpMethod.Get, PlatformMetrics.Path);
        scrape.Headers.Host = $"localhost:{PlatformMetrics.DefaultPort}";
        var response = await client.SendAsync(scrape);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("metriquee_ingest_batches_total{", text);
        Assert.Contains("outcome=\"accepted\"", text);
        Assert.Contains("metriquee_ingest_events_total{", text);
        Assert.Contains("http_server_request_duration_seconds", text);
    }

    [SkippableFact]
    public async Task Without_the_broker_a_batch_is_refused_with_503_and_Retry_After()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db(), brokerReachable: false);
        var client = factory.CreateClient();
        var (_, key) = await factory.RegisterAppAsync();

        var response = await client.SendAsync(Post(key, Json(Batch())));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(5), response.Headers.RetryAfter?.Delta);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(HealthEndpoints.ReadyPath)).StatusCode);
    }

    [SkippableFact]
    public async Task Log_config_has_an_etag_answers_304_when_unchanged_and_follows_rule_changes()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db());
        var client = await ReadyClientAsync(factory);
        var (appId, key) = await factory.RegisterAppAsync();

        async Task<HttpResponseMessage> GetConfig(string? etag = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/logs/config");
            request.Headers.Add(KeyHeader, key);
            if (etag is not null) request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag));
            return await client.SendAsync(request);
        }

        var first = await GetConfig();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var etag = first.Headers.ETag!.Tag;
        var defaults = JsonDocument.Parse(await first.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(LogLevelRuleDefaults.Rules.Count, defaults.GetProperty("logLevels").GetArrayLength());

        var unchanged = await GetConfig(etag);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync());

        await factory.Registry.SetLogLevelsAsync(appId,
            [new LogLevelRuleDocument { Category = "", Level = "Warning" }, new LogLevelRuleDocument { Category = "Orders", Level = "Debug" }],
            CancellationToken.None);

        var changed = await GetConfig(etag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(etag, changed.Headers.ETag!.Tag);
        var rules = JsonDocument.Parse(await changed.Content.ReadAsStringAsync()).RootElement.GetProperty("logLevels");
        Assert.Equal(["Warning", "Debug"], rules.EnumerateArray().Select(r => r.GetProperty("level").GetString()));

        var noKey = await client.GetAsync("/api/logs/config");
        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);
    }

    [SkippableFact]
    public async Task A_revoked_key_stops_working_at_once()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db());
        var client = await ReadyClientAsync(factory);
        var (appId, key) = await factory.RegisterAppAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(Post(key, Json(Batch())))).StatusCode);

        var app = factory.Registry.ByAppId(appId)!;
        await factory.Registry.RevokeKeyAsync(appId, app.Keys.Single().KeyId, CancellationToken.None);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Post(key, Json(Batch())))).StatusCode);
    }
}
