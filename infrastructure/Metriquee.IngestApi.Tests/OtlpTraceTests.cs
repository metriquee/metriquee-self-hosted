using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Metriquee.IngestApi.Otlp;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Hosting;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Metriquee.IngestApi.Tests;

[Collection(IngestCollection.Name)]
public sealed class OtlpTraceTests(IngestFixture fixture)
{
    private static string Db() => "otlp_" + Guid.NewGuid().ToString("N")[..12];

    private static async Task<HttpClient> ReadyClientAsync(IngestFactory factory)
    {
        var client = factory.CreateClient();
        for (var i = 0; i < 100; i++)
        {
            if ((await client.GetAsync(HealthEndpoints.ReadyPath)).IsSuccessStatusCode) return client;
            await Task.Delay(200);
        }

        throw new TimeoutException("The ingest API did not become ready.");
    }

    private async Task<List<BatchLogReceived>> QueuedAsync(string appId)
    {
        await using var connection = await fixture.ConnectRabbitAsync();
        await using var channel = await connection.CreateChannelAsync();
        var batches = new List<BatchLogReceived>();
        while (await channel.BasicGetAsync(RabbitMqSettings.QueueName, true) is { } message)
        {
            var batch = JsonSerializer.Deserialize<BatchLogReceived>(message.Body.Span)!;
            if (batch.AppId == appId) batches.Add(batch);
        }

        return batches;
    }

    [SkippableFact]
    public async Task Spans_from_the_official_OpenTelemetry_exporter_are_queued_under_the_app_of_the_key()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db());
        var client = await ReadyClientAsync(factory);
        var (appId, key) = await factory.RegisterAppAsync();

        using var source = new ActivitySource("Tests.Checkout");
        using (var provider = Sdk.CreateTracerProviderBuilder()
                   .AddSource(source.Name)
                   .SetResourceBuilder(ResourceBuilder.CreateEmpty()
                       .AddService("checkout", serviceVersion: "1.4.2")
                       .AddAttributes([new("deployment.environment.name", "production"), new("host.name", "web-1")]))
                   .AddOtlpExporter(o =>
                   {
                       o.Endpoint = new Uri(client.BaseAddress!, "/v1/traces");
                       o.Protocol = OtlpExportProtocol.HttpProtobuf;
                       o.Headers = $"X-Api-Key={key}";
                       o.ExportProcessorType = ExportProcessorType.Simple;
                       o.HttpClientFactory = () => new HttpClient();
                   })
                   .Build())
        {
            using (var parent = source.StartActivity("POST /checkout", ActivityKind.Server))
            {
                parent!.SetTag("http.request.method", "POST");
                parent.SetTag("http.response.status_code", 500);
                using (var charge = source.StartActivity("charge card", ActivityKind.Client))
                {
                    charge!.SetTag("payment.amount", 12.5);
                    charge.AddEvent(new ActivityEvent("retry", tags: new ActivityTagsCollection { ["attempt"] = 2 }));
                    charge.SetStatus(ActivityStatusCode.Error, "card declined");
                }
            }

            Assert.True(provider.ForceFlush(10_000));
        }

        var spans = (await QueuedAsync(appId)).SelectMany(b =>
        {
            Assert.Equal("production", b.Environment);
            Assert.Equal("1.4.2", b.Release);
            Assert.Equal("web-1", b.Host);
            return b.Spans;
        }).ToList();
        Assert.Equal(2, spans.Count);
        var root = Assert.Single(spans, s => s.Name == "POST /checkout");
        var child = Assert.Single(spans, s => s.Name == "charge card");
        Assert.Equal(root.TraceId, child.TraceId);
        Assert.Equal(32, root.TraceId.Length);
        Assert.Equal(root.SpanId, child.ParentSpanId);
        Assert.Null(root.ParentSpanId);
        Assert.Equal("server", root.Kind);
        Assert.Equal("client", child.Kind);
        Assert.Equal("error", child.Status);
        Assert.Equal("card declined", child.StatusMessage);
        Assert.Equal("checkout", child.Service);
        Assert.Equal("Tests.Checkout", child.Scope);
        Assert.Equal("12.5", child.Attributes!["payment.amount"]);
        Assert.Equal("500", root.Attributes!["http.response.status_code"]);
        var retry = Assert.Single(child.Events!);
        Assert.Equal("retry", retry.Name);
        Assert.Equal("2", retry.Attributes!["attempt"]);
        Assert.True(root.DurationMs >= child.DurationMs);
    }

    [SkippableFact]
    public async Task Otlp_json_is_accepted_and_bad_bodies_or_keys_are_refused()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new IngestFactory(fixture, Db());
        var client = await ReadyClientAsync(factory);
        var (appId, key) = await factory.RegisterAppAsync();

        const string json = """
            {"resourceSpans":[{"resource":{"attributes":[{"key":"service.name","value":{"stringValue":"billing"}}]},
              "scopeSpans":[{"scope":{"name":"manual"},"spans":[
                {"traceId":"5B8EFFF798038103D269B633813FC60C","spanId":"EEE19B7EC3C1B174","name":"GET /invoices",
                 "kind":"SPAN_KIND_SERVER","startTimeUnixNano":"1544712660000000000","endTimeUnixNano":"1544712661500000000",
                 "attributes":[{"key":"retries","value":{"intValue":"3"}},{"key":"tags","value":{"arrayValue":{"values":[{"stringValue":"a"},{"boolValue":true}]}}}],
                 "status":{"code":2,"message":"boom"}},
                {"traceId":"00000000000000000000000000000000","spanId":"EEE19B7EC3C1B175","name":"bad ids are skipped",
                 "startTimeUnixNano":"1544712660000000000","endTimeUnixNano":"1544712660000000000"}]}]}]}
            """;

        async Task<HttpResponseMessage> Send(string? apiKey, HttpContent content)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/traces") { Content = content };
            if (apiKey is not null) request.Headers.Add("X-Api-Key", apiKey);
            return await client.SendAsync(request);
        }

        var ok = await Send(key, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("{}", await ok.Content.ReadAsStringAsync());

        var span = Assert.Single((await QueuedAsync(appId)).SelectMany(b => b.Spans));
        Assert.Equal("5b8efff798038103d269b633813fc60c", span.TraceId);
        Assert.Equal("server", span.Kind);
        Assert.Equal(1500, span.DurationMs);
        Assert.Equal(new DateTimeOffset(2018, 12, 13, 14, 51, 0, TimeSpan.Zero), span.StartTime);
        Assert.Equal("3", span.Attributes!["retries"]);
        Assert.Equal("[\"a\",\"true\"]", span.Attributes["tags"]);
        Assert.Equal("error", span.Status);
        Assert.Equal("billing", span.Service);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(null, new StringContent(json, Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType,
            (await Send(key, new StringContent(json, Encoding.UTF8, "text/plain"))).StatusCode);
        var garbage = new ByteArrayContent([0x0A, 0xFF, 0x01]);
        garbage.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(key, garbage)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(key, new StringContent("{\"resourceSpans\":", Encoding.UTF8, "application/json"))).StatusCode);
    }

    [Fact]
    public void Truncated_or_malformed_protobuf_is_a_format_error()
    {
        Assert.Throws<FormatException>(() => OtlpTraceDecoder.DecodeProtobuf([0x0A, 0x05, 0x01]));
        Assert.Throws<FormatException>(() => OtlpTraceDecoder.DecodeProtobuf([0x00]));
        Assert.Empty(OtlpTraceDecoder.DecodeProtobuf([]));
    }
}
