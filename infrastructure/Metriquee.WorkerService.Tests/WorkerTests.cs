using System.Net;
using System.Text;
using System.Text.Json;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Diagnostics;
using Metriquee.Shared.Hosting;
using Metriquee.Shared.Jobs;
using Metriquee.Shared.Retention;
using Metriquee.Shared.Rollups;
using Metriquee.WorkerService.Consumers;
using Metriquee.WorkerService.Search;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using RabbitMQ.Client;

namespace Metriquee.WorkerService.Tests;

[Collection(WorkerCollection.Name)]
public sealed class WorkerTests(WorkerFixture fixture)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    // A batch with every kind of telemetry; the event ids make a resend map to the same documents.
    private static BatchLogReceived Batch(string appId, DateTimeOffset at, Guid? seed = null)
    {
        var ids = Enumerable.Range(0, 8).Select(i => Id(seed ?? Guid.NewGuid(), i)).ToList();
        var traceId = ids[0].ToString("N");
        return new BatchLogReceived
        {
            AppId = appId,
            KeyId = "key-1",
            FlushedAt = at,
            ReceivedAt = at,
            Environment = "production",
            Release = "1.4.0",
            Host = "web-1",
            HttpEvents = Enumerable.Range(0, 3).Select(i => new HttpEventDto
            {
                Id = ids[i], Timestamp = at.AddSeconds(i), Path = $"/orders/{i + 1}", Route = "/orders/{id}",
                Method = "GET", StatusCode = i == 2 ? 500 : 200, DurationMs = 10.5 + i,
                Headers = new Dictionary<string, string?[]>(), TraceId = $"trace-{i}", ResponseSizeBytes = 100
            }).ToList(),
            ExceptionEvents =
            [
                new ExceptionEventDto
                {
                    Id = ids[3], Timestamp = at, Type = "System.InvalidOperationException", Message = "Order 3 failed",
                    StackTrace = "   at Shop.Orders.OrderService.Pay(Int32 id) in /src/OrderService.cs:line 12",
                    TraceId = "trace-2", Path = "/orders/3", Route = "/orders/{id}", Method = "GET"
                }
            ],
            MetricsEvents = [new MetricsEventDto { Id = ids[4], Timestamp = at, CpuProcessPercent = 12.5, WorkingSetBytes = 1 << 28 }],
            HealthEvents =
            [
                new HealthEventDto
                {
                    Id = ids[5], Timestamp = at, Category = "readiness", Status = "Healthy",
                    Entries = new Dictionary<string, HealthEntryDto> { ["db"] = new() { Status = "Healthy" } }
                }
            ],
            LogEvents = Enumerable.Range(0, 2).Select(i => new LogEventDto
            {
                Id = ids[6 + i], Timestamp = at, Level = "Information", Category = "Shop.Orders",
                Message = $"Order {i} placed"
            }).ToList(),
            Spans =
            [
                new SpanDto
                {
                    TraceId = traceId, SpanId = "00f067aa0ba902b7", Name = "GET /orders/{id}", Kind = "server",
                    StartTime = at, DurationMs = 12, Status = "ok", Service = "orders",
                    Attributes = new Dictionary<string, string> { ["http.route"] = "/orders/{id}" }
                },
                new SpanDto
                {
                    TraceId = traceId, SpanId = "00f067aa0ba902b8", ParentSpanId = "00f067aa0ba902b7",
                    Name = "SELECT orders", Kind = "client", StartTime = at.AddMilliseconds(2), DurationMs = 7,
                    Status = "error", StatusMessage = "timeout", Service = "orders",
                    Events = [new SpanEventItemDto { Timestamp = at.AddMilliseconds(5), Name = "exception" }]
                }
            ]
        };
    }

    private static Guid Id(Guid seed, int i)
    {
        var bytes = seed.ToByteArray();
        bytes[15] = (byte)i;
        return new Guid(bytes);
    }

    private static async Task ProcessAsync(WorkerFactory factory, BatchLogReceived batch)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BatchLogReceivedConsumer>()
            .ProcessAsync(batch, Guid.NewGuid().ToString("N"), CancellationToken.None);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what, int seconds = 60)
    {
        for (var i = 0; i < seconds * 5; i++)
        {
            if (await condition()) return;
            await Task.Delay(200);
        }

        throw new TimeoutException($"Timed out waiting for {what}.");
    }

    private static async Task<HttpClient> StartedAsync(WorkerFactory factory)
    {
        var client = factory.CreateClient();
        await WaitUntilAsync(async () => (await client.GetAsync(HealthEndpoints.ReadyPath)).IsSuccessStatusCode,
            "the worker to be ready");
        return client;
    }

    private static async Task<JobDocument> RunJobAsync(WorkerFactory factory, string type, string appId)
    {
        var jobs = factory.Services.GetRequiredService<JobStore>();
        var job = await jobs.EnqueueAsync(type, appId, CancellationToken.None);
        JobDocument? current = null;
        await WaitUntilAsync(async () =>
        {
            current = await jobs.GetAsync(job.Id, CancellationToken.None);
            return current?.Status is JobStatuses.Done or JobStatuses.Failed;
        }, $"the {type} job");
        Assert.Equal(JobStatuses.Done, current!.Status);
        return current;
    }

    private static FilterDefinition<BsonDocument> OfApp(string appId) => new BsonDocument("AppId", appId);

    private static DateTime Date(BsonDocument doc, string field) => doc[field].ToUniversalTime();

    [SkippableFact]
    public async Task A_queued_batch_is_stored_once_with_expiry_rollups_search_documents_and_metrics()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new WorkerFactory(fixture);
        var client = await StartedAsync(factory);
        var appId = await factory.RegisterAppAsync();
        var at = Now.AddHours(-1);
        var body = JsonSerializer.SerializeToUtf8Bytes(Batch(appId, at, Guid.NewGuid()));

        // A redelivery (same message id) and an SDK resend (new message id, same event ids).
        await using var connection = await fixture.ConnectRabbitAsync();
        await using var channel = await connection.CreateChannelAsync();
        foreach (var messageId in new[] { "m-1", "m-1", "m-2" })
            await channel.BasicPublishAsync(RabbitMqSettings.ExchangeName, "", false,
                new BasicProperties { MessageId = messageId, DeliveryMode = DeliveryModes.Persistent }, body);

        await WaitUntilAsync(async () => (await fixture.SearchDocsAsync(appId)).Count >= 7, "the batch to be indexed");
        await WaitUntilAsync(async () => await channel.MessageCountAsync(RabbitMqSettings.QueueName) == 0,
            "the queue to drain");
        await Task.Delay(2000); // any double processing would show by now

        var http = await factory.Raw(TelemetryCollections.HttpEvents).Find(OfApp(appId)).ToListAsync();
        Assert.Equal(3, http.Count);
        Assert.All(http, d => Assert.Equal(Date(d, "Timestamp").AddDays(7), Date(d, "ExpireAt")));
        Assert.All(http, d => Assert.True(d["RolledUp"].AsBoolean));

        var exceptions = await factory.Raw(TelemetryCollections.ExceptionEvents).Find(OfApp(appId)).ToListAsync();
        Assert.Equal(Date(exceptions.Single(), "Timestamp").AddDays(30), Date(exceptions.Single(), "ExpireAt"));
        var issue = await factory.Raw(TelemetryCollections.ExceptionIssues).Find(OfApp(appId)).SingleAsync();
        Assert.Equal(1, issue["Count"].ToInt64());

        foreach (var collection in new[]
                 {
                     TelemetryCollections.MetricsEvents, TelemetryCollections.HealthEvents, TelemetryCollections.LogEvents,
                     TelemetryCollections.Spans
                 })
            Assert.All(await factory.Raw(collection).Find(OfApp(appId)).ToListAsync(),
                d => Assert.Equal(Date(d, "Timestamp").AddDays(7), Date(d, "ExpireAt")));

        // Spans are stored once (their _id comes from the trace and span ids); attributes as { k, v } pairs.
        var spans = await factory.Raw(TelemetryCollections.Spans).Find(OfApp(appId)).ToListAsync();
        Assert.Equal(2, spans.Count);
        var root = spans.Single(d => d["Kind"] == "server");
        Assert.Equal("/orders/{id}", root["Attributes"][0]["v"].AsString);
        Assert.Equal("http.route", root["Attributes"][0]["k"].AsString);
        Assert.Equal("exception", spans.Single(d => d["Kind"] == "client")["Events"][0]["Name"].AsString);

        var minute = await factory.Raw(HttpRollups.Minute).Find(OfApp(appId)).ToListAsync();
        Assert.Equal(3, minute.Sum(d => d["Count"].ToInt64()));
        Assert.Equal(1, minute.Where(d => d["StatusClass"] == 5).Sum(d => d["Count"].ToInt64()));
        Assert.All(minute, d => Assert.Equal(Date(d, "T").AddDays(HttpRollups.MinuteDays), Date(d, "ExpireAt")));
        var hour = await factory.Raw(HttpRollups.Hour).Find(OfApp(appId)).ToListAsync();
        Assert.Equal(3, hour.Sum(d => d["Count"].ToInt64()));
        Assert.Equal(300, hour.Sum(d => d["B"].ToInt64()));
        Assert.All(hour, d => Assert.Equal(Date(d, "T").AddDays(7), Date(d, "ExpireAt")));

        // Everything but the metrics sample, which is not indexed.
        var search = await fixture.SearchDocsAsync(appId);
        Assert.Equal(7, search.Count);
        Assert.Equal(3, search.Count(d => d.GetProperty("eventType").GetString() == "http"));
        Assert.DoesNotContain(search, d => d.GetProperty("eventType").GetString() == "metrics");

        // /metrics answers on the internal port only.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(PlatformMetrics.Path)).StatusCode);
        var scrape = new HttpRequestMessage(HttpMethod.Get, PlatformMetrics.Path);
        scrape.Headers.Host = $"localhost:{PlatformMetrics.DefaultPort}";
        var metrics = await (await client.SendAsync(scrape)).Content.ReadAsStringAsync();
        Assert.Contains("metriquee_worker_batches_total{", metrics);
        Assert.Contains("outcome=\"stored\"", metrics);
        Assert.Contains("metriquee_worker_mongo_write_duration_seconds_bucket{", metrics);
        Assert.Contains("metriquee_worker_search_write_duration_seconds_bucket{", metrics);
        Assert.Contains("metriquee_worker_batch_lag_seconds_bucket{", metrics);
        Assert.Contains("metriquee_worker_events_total{", metrics);
    }

    [SkippableFact]
    public async Task Errors_of_a_JavaScript_sdk_are_grouped_by_the_apps_own_functions()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new WorkerFactory(fixture);
        await StartedAsync(factory);
        var appId = await factory.RegisterAppAsync();

        // The same error on two servers, with other lines and packages: one issue.
        foreach (var (host, stack) in new[]
                 {
                     ("web-1", "    at pay (/srv/a/src/orders.js:10:5)\n    at next (/srv/a/node_modules/router/index.js:1:1)"),
                     ("web-2", "    at async pay (/srv/b/src/orders.js:12:5)")
                 })
            await ProcessAsync(factory, new BatchLogReceived
            {
                AppId = appId, KeyId = "key-1", FlushedAt = Now, ReceivedAt = Now, Host = host,
                Sdk = new SdkInfoDto { Name = "@metriquee/node", Language = "javascript" },
                ExceptionEvents =
                [
                    new ExceptionEventDto
                    {
                        Id = Guid.NewGuid(), Timestamp = Now, Type = "Error", Message = "Payment refused",
                        StackTrace = stack, TraceId = "t-" + host
                    }
                ]
            });

        var issue = await factory.Raw(TelemetryCollections.ExceptionIssues).Find(OfApp(appId)).SingleAsync();
        Assert.Equal(2, issue["Count"].ToInt64());
    }

    [SkippableFact]
    public async Task An_unparseable_message_goes_to_the_dead_letter_queue()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new WorkerFactory(fixture);
        await StartedAsync(factory);
        var marker = "not json " + Guid.NewGuid();

        await using var connection = await fixture.ConnectRabbitAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.BasicPublishAsync(RabbitMqSettings.ExchangeName, "", false, new BasicProperties(),
            Encoding.UTF8.GetBytes(marker));

        var found = false;
        await WaitUntilAsync(async () =>
        {
            while (await channel.BasicGetAsync(RabbitMqSettings.DeadLetterQueueName, true) is { } message)
                found |= Encoding.UTF8.GetString(message.Body.Span) == marker;
            return found;
        }, "the message in the dead-letter queue");
    }

    [SkippableFact]
    public async Task A_retention_change_recomputes_expiry_and_deletes_expired_search_documents()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new WorkerFactory(fixture);
        await StartedAsync(factory);
        var appId = await factory.RegisterAppAsync();
        await ProcessAsync(factory, Batch(appId, Now.AddDays(-10)));
        await ProcessAsync(factory, Batch(appId, Now.AddHours(-1)));
        // 7 documents of the first batch; the second one's health report repeats the first and is not indexed.
        Assert.Equal(13, (await fixture.SearchDocsAsync(appId)).Count);

        await factory.Registry.SetRetentionAsync(appId,
            new RetentionPolicy { HttpDays = 3, ExceptionDays = 30, MetricsDays = 7, HealthDays = 7, LogDays = null },
            CancellationToken.None);
        await RunJobAsync(factory, JobTypes.RetentionApply, appId);

        var http = await factory.Raw(TelemetryCollections.HttpEvents).Find(OfApp(appId)).ToListAsync();
        Assert.All(http, d => Assert.Equal(Date(d, "Timestamp").AddDays(3), Date(d, "ExpireAt")));
        var logs = await factory.Raw(TelemetryCollections.LogEvents).Find(OfApp(appId)).ToListAsync();
        Assert.All(logs, d => Assert.False(d.Contains("ExpireAt")));
        Assert.All(await factory.Raw(HttpRollups.Hour).Find(OfApp(appId)).ToListAsync(),
            d => Assert.Equal(Date(d, "T").AddDays(3), Date(d, "ExpireAt")));
        Assert.All(await factory.Raw(HttpRollups.Minute).Find(OfApp(appId)).ToListAsync(),
            d => Assert.Equal(Date(d, "T").AddDays(HttpRollups.MinuteDays), Date(d, "ExpireAt")));

        // Search: the 10-day-old HTTP and health documents are past their days; the logs are kept without
        // limit and the exception within its 30 days.
        var search = await fixture.SearchDocsAsync(appId);
        var old = search.Where(d => d.GetProperty("@timestamp").GetDateTimeOffset() < Now.AddDays(-5)).ToList();
        Assert.Equal(["exception", "log", "log"],
            old.Select(d => d.GetProperty("eventType").GetString()).Order());
        Assert.Equal(6, search.Count - old.Count);
    }

    [SkippableFact]
    public async Task Only_health_reports_that_change_a_status_are_indexed()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new WorkerFactory(fixture);
        await StartedAsync(factory);
        var appId = await factory.RegisterAppAsync();

        HealthEventDto Report(int second, string status, string db) => new()
        {
            Id = Guid.NewGuid(), Timestamp = Now.AddMinutes(-10).AddSeconds(second), Category = "readiness",
            Status = status, Entries = new Dictionary<string, HealthEntryDto>
            {
                ["db"] = new() { Status = db }, ["cache"] = new() { Status = "Healthy" }
            }
        };

        BatchLogReceived Health(params HealthEventDto[] reports) => new()
        {
            AppId = appId, KeyId = "key-1", FlushedAt = Now, ReceivedAt = Now, Environment = "production",
            Host = "web-1", HealthEvents = reports.ToList()
        };

        // First report, a repeat, a degraded check (overall status unchanged), the same again, then healthy.
        await ProcessAsync(factory, Health(Report(0, "Healthy", "Healthy"), Report(10, "Healthy", "Healthy")));
        await ProcessAsync(factory, Health(Report(20, "Healthy", "Degraded"), Report(30, "Healthy", "Degraded")));
        await ProcessAsync(factory, Health(Report(40, "Healthy", "Healthy")));

        Assert.Equal(5, await factory.Raw(TelemetryCollections.HealthEvents).CountDocumentsAsync(OfApp(appId)));
        var indexed = (await fixture.SearchDocsAsync(appId))
            .Select(d => d.GetProperty("@timestamp").GetDateTimeOffset())
            .Order()
            .ToList();
        Assert.Equal([0, 20, 40], indexed.Select(t => (int)Math.Round((t - Now.AddMinutes(-10)).TotalSeconds)));
    }

    [SkippableFact]
    public async Task Deleting_an_app_removes_all_its_data_and_leaves_other_apps_alone()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new WorkerFactory(fixture);
        await StartedAsync(factory);
        var doomed = await factory.RegisterAppAsync("doomed-api");
        var kept = await factory.RegisterAppAsync("kept-api");
        await ProcessAsync(factory, Batch(doomed, Now.AddMinutes(-5)));
        await ProcessAsync(factory, Batch(kept, Now.AddMinutes(-5)));

        await factory.Registry.MarkDeletingAsync(doomed, CancellationToken.None);
        // Batches still queued for an app being deleted are dropped.
        await ProcessAsync(factory, Batch(doomed, Now));
        await RunJobAsync(factory, JobTypes.AppDelete, doomed);

        foreach (var telemetry in TelemetryCollections.All)
            Assert.Equal(0, await factory.Raw(telemetry.Collection).CountDocumentsAsync(OfApp(doomed)));
        Assert.Empty(await fixture.SearchDocsAsync(doomed));
        await factory.Registry.RefreshAsync(CancellationToken.None);
        Assert.Null(factory.Registry.ByAppId(doomed));

        Assert.Equal(3, await factory.Raw(TelemetryCollections.HttpEvents).CountDocumentsAsync(OfApp(kept)));
        Assert.Equal(7, (await fixture.SearchDocsAsync(kept)).Count); // a batch's documents, metrics are not indexed
        Assert.NotNull(factory.Registry.ByAppId(kept));
    }

    [SkippableFact]
    public async Task The_search_stream_rolls_over_daily_and_empty_old_backing_indices_are_deleted()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new WorkerFactory(fixture);
        await StartedAsync(factory);

        var template = (await fixture.GetJsonAsync("_index_template/log-events"))
            .GetProperty("index_templates")[0].GetProperty("index_template");
        Assert.Equal(200, template.GetProperty("priority").GetInt32());
        var settings = template.GetProperty("template").GetProperty("settings").GetProperty("index");
        Assert.Equal("log-events", settings.GetProperty("lifecycle").GetProperty("name").GetString());
        var properties = template.GetProperty("template").GetProperty("mappings").GetProperty("properties");
        Assert.Equal("double", properties.GetProperty("durationMs").GetProperty("type").GetString());

        var phases = (await fixture.GetJsonAsync("_ilm/policy/log-events"))
            .GetProperty("log-events").GetProperty("policy").GetProperty("phases");
        Assert.Equal("1d", phases.GetProperty("hot").GetProperty("actions").GetProperty("rollover")
            .GetProperty("max_age").GetString());
        Assert.False(phases.TryGetProperty("delete", out _)); // deletion is per app, by the worker

        var appId = await factory.RegisterAppAsync();
        await ProcessAsync(factory, Batch(appId, Now.AddMinutes(-5)));
        // Tests run one after another: clear what earlier ones indexed, so the backing index ends up empty
        // (a delete by query sees only refreshed documents).
        await fixture.Elastic.PostAsync("log-events/_refresh", null);
        await fixture.Elastic.PostAsync("log-events/_delete_by_query?refresh=true&conflicts=proceed",
            new StringContent("""{"query":{"bool":{"must_not":{"term":{"appId":"__none__"}}}}}""", Encoding.UTF8,
                "application/json"));
        (await fixture.Elastic.PostAsync("log-events/_rollover", null)).EnsureSuccessStatusCode();
        await ProcessAsync(factory, Batch(appId, Now));

        // As metriquee_writer: the backing index before the rollover is empty now and goes.
        var maintenance = factory.Services.GetRequiredService<SearchMaintenance>();
        var deleted = await maintenance.DeleteEmptyBackingIndicesAsync(CancellationToken.None);
        Assert.Single(deleted);
        var indices = (await fixture.GetJsonAsync("_data_stream/log-events"))
            .GetProperty("data_streams")[0].GetProperty("indices");
        Assert.DoesNotContain(indices.EnumerateArray(), i => i.GetProperty("index_name").GetString() == deleted[0]);
        // The second batch's 7 documents less its health report, whose status did not change.
        Assert.Equal(6, (await fixture.SearchDocsAsync(appId)).Count);
    }
    [SkippableFact]
    public async Task User_tags_and_sample_weight_are_stored_and_counted()
    {
        Skip.IfNot(fixture.Available, "Docker is not available.");
        await using var factory = new WorkerFactory(fixture);
        var appId = await factory.RegisterAppAsync();
        var at = Now.AddMinutes(-30);
        var user = new EventUserDto { Id = "u-7", Email = " ada@example.com ", Name = "  " };
        var tags = new Dictionary<string, string> { ["tenant"] = "acme", ["$bad"] = "x", ["a.b"] = "y", ["long"] = new string('v', 300) };
        var batch = Batch(appId, at) with
        {
            HttpEvents =
            [
                new HttpEventDto
                {
                    Id = Guid.NewGuid(), Timestamp = at, Path = "/orders/1", Route = "/orders/{id}", Method = "GET",
                    StatusCode = 200, DurationMs = 5, Headers = new Dictionary<string, string?[]>(), TraceId = "t-1",
                    User = user, Tags = tags, SampleRate = 0.25
                },
                new HttpEventDto
                {
                    Id = Guid.NewGuid(), Timestamp = at, Path = "/orders/2", Route = "/orders/{id}", Method = "GET",
                    StatusCode = 500, DurationMs = 5, Headers = new Dictionary<string, string?[]>(), TraceId = "t-2"
                }
            ],
            ExceptionEvents =
            [
                new ExceptionEventDto
                {
                    Id = Guid.NewGuid(), Timestamp = at, Type = "System.TimeoutException", Message = "slow",
                    StackTrace = "", TraceId = "t-1", User = user, Tags = tags, Handled = true
                }
            ]
        };
        await ProcessAsync(factory, batch);

        var sampled = await factory.Raw(TelemetryCollections.HttpEvents).Find(new BsonDocument("TraceId", "t-1")).SingleAsync();
        Assert.Equal(4, sampled["Weight"].ToDouble());
        Assert.Equal("u-7", sampled["User"]["Id"].AsString);
        Assert.Equal("ada@example.com", sampled["User"]["Email"].AsString);
        Assert.False(sampled["User"].AsBsonDocument.Contains("Name"));
        var stored = sampled["Tags"].AsBsonDocument;
        Assert.Equal(["tenant", "long"], stored.Names.ToArray());
        Assert.Equal(200, stored["long"].AsString.Length);
        Assert.False((await factory.Raw(TelemetryCollections.HttpEvents).Find(new BsonDocument("TraceId", "t-2")).SingleAsync())
            .Contains("Weight"));

        // The sampled request counts as 4 in the rollups.
        var minute = await factory.Raw(HttpRollups.Minute).Find(OfApp(appId)).ToListAsync();
        Assert.Equal(5, minute.Sum(d => d["Count"].ToDouble()));

        var ex = await factory.Raw(TelemetryCollections.ExceptionEvents).Find(OfApp(appId)).SingleAsync();
        Assert.True(ex["Handled"].AsBoolean);
        Assert.Equal("acme", ex["Tags"]["tenant"].AsString);

        var search = await fixture.SearchDocsAsync(appId);
        Assert.Contains(search, d => d.GetProperty("searchText").GetString()!.Contains("tenant:acme"));
    }
}
