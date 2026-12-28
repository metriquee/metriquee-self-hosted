using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Endpoints;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Diagnostics;
using Metriquee.Shared.Exceptions;
using Metriquee.Shared.Rollups;
using Metriquee.Shared.Uptime;
using Metriquee.Shared.Configuration;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Jobs;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace Metriquee.QueryApi.Tests;

[Collection(MongoCollectionFixture.Name)]
public class QueryApiTests(MongoFixture mongo)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string AppId = QueryApiFactory.TestAppId;

    [SkippableFact]
    public async Task Query_route_requires_authentication()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = ctx.Factory.CreateClient();

        var anonymous = await client.GetAsync("/api/apps");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        client = await RegisterOperatorAsync(ctx);
        var authorized = await client.GetAsync("/api/apps");
        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
    }

    [SkippableFact]
    public async Task Unknown_app_returns_404()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = await AuthedAsync(ctx);

        var resp = await client.GetAsync($"/api/apps/deadbeefdeadbeef/overview{Window()}");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [SkippableFact]
    public async Task Endpoints_aggregation_computes_count_and_error_rate()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;

        var events = new List<HttpEventReadModel>();
        for (var i = 0; i < 7; i++) events.Add(Http("/a", "GET", 200, 10, now, $"ok-{i}"));
        events.Add(Http("/a", "GET", 404, 10, now, "missing"));
        for (var i = 0; i < 2; i++) events.Add(Http("/a", "GET", 500, 100, now, $"err-{i}"));
        await ctx.Http().InsertManyAsync(events);

        var client = await AuthedAsync(ctx);
        var resp = await client.GetAsync($"/api/apps/{AppId}/endpoints{Window()}");
        resp.EnsureSuccessStatusCode();

        var aggregates = await resp.Content.ReadFromJsonAsync<List<EndpointAggregate>>(Json);
        var a = Assert.Single(aggregates!, x => x.Route == "/a" && x.Method == "GET");

        Assert.Equal(10L, a.Count);
        Assert.Equal(2L, a.StatusClasses.FiveXx);
        Assert.Equal(7L, a.StatusClasses.TwoXx);
        Assert.Equal(10.0, a.ClientErrorPct, 3);
        Assert.Equal(20.0, a.ServerErrorPct, 3);
    }

    [SkippableFact]
    public async Task Throughput_is_the_last_minute_the_peak_minute_and_the_average_over_busy_minutes()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        var to = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero);
        var from = to.AddMinutes(-30);

        // 2 requests 20 minutes ago, 6 ten minutes ago, 3 in the last minute; nothing in the other minutes.
        var events = new List<HttpEventReadModel>();
        for (var i = 0; i < 2; i++) events.Add(Http("/r", "GET", 200, 5, to.AddMinutes(-20).AddSeconds(5 + i), $"a{i}"));
        for (var i = 0; i < 6; i++) events.Add(Http("/r", "GET", 200, 5, to.AddMinutes(-10).AddSeconds(5 + i), $"b{i}"));
        for (var i = 0; i < 3; i++) events.Add(Http("/r", "GET", 200, 5, to.AddSeconds(-40 + i * 10), $"c{i}"));
        await ctx.Http().InsertManyAsync(events);

        var client = await AuthedAsync(ctx);
        var window = $"?from={Uri.EscapeDataString(from.ToString("o"))}&to={Uri.EscapeDataString(to.ToString("o"))}";
        var overview = await client.GetFromJsonAsync<OverviewResponse>($"/api/apps/{AppId}/overview{window}", Json);
        Assert.Equal(11, overview!.Http.Count);
        Assert.Equal(3 / 60.0, overview.Http.RpsLastMinute, 6);
        Assert.Equal(6 / 60.0, overview.Http.RpsPeak, 6);

        var endpoints = await client.GetFromJsonAsync<List<EndpointAggregate>>($"/api/apps/{AppId}/endpoints{window}", Json);
        Assert.Equal(11 / 180.0, Assert.Single(endpoints!).ActiveRps!.Value, 6);
    }

    [SkippableFact]
    public async Task The_peak_is_never_below_the_last_minute_rate()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        var minute = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero);
        var to = minute.AddSeconds(30);
        var from = to.AddMinutes(-30);

        // Rising traffic: 4 requests late in the previous calendar minute and 4 early in this one. The last
        // 60 seconds hold all 8, while neither calendar minute holds more than 4.
        var events = new List<HttpEventReadModel>();
        for (var i = 0; i < 4; i++) events.Add(Http("/p", "GET", 200, 5, minute.AddSeconds(-20 + i), $"p{i}"));
        for (var i = 0; i < 4; i++) events.Add(Http("/p", "GET", 200, 5, minute.AddSeconds(5 + i), $"q{i}"));
        await ctx.Http().InsertManyAsync(events);

        var client = await AuthedAsync(ctx);
        var window = $"?from={Uri.EscapeDataString(from.ToString("o"))}&to={Uri.EscapeDataString(to.ToString("o"))}";
        var overview = await client.GetFromJsonAsync<OverviewResponse>($"/api/apps/{AppId}/overview{window}", Json);
        Assert.Equal(8 / 60.0, overview!.Http.RpsLastMinute, 6);
        Assert.Equal(8 / 60.0, overview.Http.RpsPeak, 6);
    }

    [SkippableFact]
    public async Task Gc_series_count_collections_per_minute_per_process()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var from = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var to = from.AddMinutes(10);

        BsonDocument Sample(string host, int minute, int second, int gen0) => new()
        {
            { "AppId", AppId }, { "Host", host }, { "Environment", "prod" },
            { "Timestamp", new BsonDateTime(from.AddMinutes(minute).AddSeconds(second).UtcDateTime) },
            { "Gen0Collections", gen0 }, { "Gen1Collections", 0 }, { "Gen2Collections", 0 }
        };

        await ctx.Raw(MongoCollections.MetricsEvents).InsertManyAsync(new[]
        {
            // web-1: 6 collections in minute 1, 4 in minute 2, then it restarts in minute 3 and makes 2.
            Sample("web-1", 1, 10, 100), Sample("web-1", 1, 40, 106), Sample("web-1", 2, 10, 110),
            Sample("web-1", 3, 10, 3), Sample("web-1", 3, 40, 5),
            // web-2 starts in minute 2 and makes 2 there.
            Sample("web-2", 2, 10, 50), Sample("web-2", 2, 50, 52)
        });

        var client = await AuthedAsync(ctx);
        var metrics = await client.GetFromJsonAsync<MetricsResponse>(
            $"/api/apps/{AppId}/metrics?from={Uri.EscapeDataString(from.ToString("o"))}&to={Uri.EscapeDataString(to.ToString("o"))}&series=gc&step=1m",
            Json);

        double? At(int minute) => metrics!.Series["gcGen0"].Single(p => p.T == from.AddMinutes(minute)).V;
        Assert.Equal(6, At(1));
        Assert.Equal(6, At(2));
        Assert.Equal(2, At(3));
        Assert.Null(At(4));
        Assert.Equal(0, metrics!.Series["gcGen2"].Single(p => p.T == from.AddMinutes(2)).V);
    }

    [SkippableFact]
    public async Task Runtime_series_an_app_does_not_send_are_empty_not_zero()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var from = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        BsonDocument Sample(int second, double mean, double p99) => new()
        {
            { "AppId", AppId }, { "Host", "node-1" }, { "Environment", "prod" },
            { "Timestamp", new BsonDateTime(from.AddMinutes(1).AddSeconds(second).UtcDateTime) },
            { "CpuProcessPercent", 5.0 }, { "EventLoopDelayMs", mean }, { "EventLoopDelayP99Ms", p99 }
        };

        await ctx.Raw(MongoCollections.MetricsEvents).InsertManyAsync(new[] { Sample(0, 1, 10), Sample(30, 3, 40) });

        var client = await AuthedAsync(ctx);
        var metrics = await client.GetFromJsonAsync<MetricsResponse>(
            $"/api/apps/{AppId}/metrics?from={Uri.EscapeDataString(from.ToString("o"))}&to={Uri.EscapeDataString(from.AddMinutes(5).ToString("o"))}&step=1m",
            Json);

        double? At(string series) => metrics!.Series[series].Single(p => p.T == from.AddMinutes(1)).V;
        Assert.Equal(5, At("cpu"));
        Assert.Equal(2, At("eventLoopDelay"));
        Assert.Equal(40, At("eventLoopDelayP99"));
        foreach (var series in new[] { "gcGen0", "gcGen1", "gcGen2", "threadpoolAvailableWorker", "threadpoolAvailableIo" })
            Assert.All(metrics!.Series[series], p => Assert.Null(p.V));
    }

    [SkippableFact]
    public async Task Requests_group_by_route_and_filter_by_route_or_path_prefix()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        var templated = Http("/orders/41", "GET", 200, 5, now, "a");
        templated.Route = "/orders/{orderId}";
        await ctx.Http().InsertManyAsync(new[]
        {
            templated, Http("/files/6f1c2a6e0b8a4c559a51", "GET", 200, 5, now, "b"),
            Http("/files/7a1c2a6e0b8a4c559a52", "GET", 404, 5, now, "c")
        });

        var client = await AuthedAsync(ctx);
        var endpoints = await client.GetFromJsonAsync<List<EndpointAggregate>>($"/api/apps/{AppId}/endpoints{Window()}", Json);
        Assert.Equal(["/files/{id}", "/orders/{orderId}"], endpoints!.Select(e => e.Route).Order());

        var byRoute = await client.GetFromJsonAsync<Paged<HttpListItem>>(
            $"/api/apps/{AppId}/http{Window()}&route={Uri.EscapeDataString("/files/{id}")}", Json);
        Assert.Equal(2, byRoute!.Items.Count);
        var byPath = await client.GetFromJsonAsync<Paged<HttpListItem>>($"/api/apps/{AppId}/http{Window()}&path=/ord", Json);
        Assert.Equal("/orders/41", Assert.Single(byPath!.Items).Path);
    }

    [SkippableFact]
    public async Task Http_series_has_a_point_per_bucket_and_no_latency_where_there_were_no_requests()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var to = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var from = to.AddMinutes(-10);
        await ctx.Http().InsertManyAsync(new[]
        {
            Http("/a", "GET", 200, 0.4, from.AddMinutes(1).AddSeconds(5), "a"),
            Http("/a", "GET", 500, 12.5, from.AddMinutes(1).AddSeconds(20), "b"),
            Http("/a", "GET", 200, 3, from.AddMinutes(7), "c")
        });

        var client = await AuthedAsync(ctx);
        var series = await client.GetFromJsonAsync<HttpSeriesResponse>(
            $"/api/apps/{AppId}/http/series?from={Uri.EscapeDataString(from.ToString("o"))}&to={Uri.EscapeDataString(to.ToString("o"))}&step=1m", Json);

        Assert.Equal(11, series!.Points.Count);
        var busy = series.Points.Single(p => p.T == from.AddMinutes(1));
        Assert.Equal(2, busy.Count);
        Assert.Equal(1, busy.Errors5xx);
        Assert.NotNull(busy.P50);
        var empty = series.Points.Single(p => p.T == from.AddMinutes(3));
        Assert.Equal(0, empty.Count);
        Assert.Null(empty.P95);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(
            $"/api/apps/{AppId}/http/series?from={Uri.EscapeDataString(to.AddDays(-30).ToString("o"))}&to={Uri.EscapeDataString(to.ToString("o"))}&step=1s")).StatusCode);
    }

    [SkippableFact]
    public async Task Ranges_over_an_hour_are_read_from_the_rollups()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var to = DateTimeOffset.UtcNow;
        var from = to.AddHours(-6);
        var t = from.AddHours(2).UtcDateTime;
        var requests = Enumerable.Range(0, 100)
            .Select(i => new RollupInput("prod", "1.0", "/orders/{id}", "GET", i < 10 ? 500 : 200, t.AddSeconds(i), i + 1, 200))
            .Append(new RollupInput("prod", "1.0", "/health", "GET", 200, t, 0.05, null))
            .ToList();
        var (minute, hour) = HttpRollups.Upserts(AppId, requests, Metriquee.Shared.Retention.RetentionPolicy.Defaults);
        await ctx.Raw(HttpRollups.Minute).BulkWriteAsync(minute);
        await ctx.Raw(HttpRollups.Hour).BulkWriteAsync(hour);

        var client = await AuthedAsync(ctx);
        var window = $"?from={Uri.EscapeDataString(from.ToString("o"))}&to={Uri.EscapeDataString(to.ToString("o"))}";
        var overview = await client.GetFromJsonAsync<OverviewResponse>($"/api/apps/{AppId}/overview{window}", Json);
        Assert.Equal(101, overview!.Http.Count);
        Assert.Equal(10 / 101.0, overview.Http.ErrorRate5xx, 6);
        Assert.InRange(overview.Http.LatencyMs.P50, 50 * 0.92, 50 * 1.08);
        Assert.InRange(overview.Http.LatencyMs.P99, 99 * 0.92, 100 * 1.08);

        var endpoints = await client.GetFromJsonAsync<List<EndpointAggregate>>($"/api/apps/{AppId}/endpoints{window}", Json);
        var orders = Assert.Single(endpoints!, e => e.Route == "/orders/{id}");
        Assert.Equal(100, orders.Count);
        Assert.Equal(10, orders.StatusClasses.FiveXx);
        Assert.Equal(200, orders.AvgResponseBytes);
        Assert.Null(Assert.Single(endpoints!, e => e.Route == "/health").AvgResponseBytes);

        var series = await client.GetFromJsonAsync<HttpSeriesResponse>($"/api/apps/{AppId}/http/series{window}&step=1h", Json);
        Assert.Equal(101, series!.Points.Sum(p => p.Count));
        Assert.Contains(series.Points, p => p is { Count: 0, P95: null });
    }

    [SkippableFact]
    public async Task Trace_correlation_returns_http_and_exception()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        const string trace = "trace-xyz";

        await ctx.Http().InsertOneAsync(Http("/t", "POST", 500, 42, now, trace));
        await ctx.Exceptions().InsertOneAsync(new ExceptionEventReadModel
        {
            Id = ObjectId.GenerateNewId(),
            AppId = AppId,
            Timestamp = now,
            Type = "System.InvalidOperationException",
            Message = "boom",
            StackTrace = "   at Foo()",
            TraceId = trace,
            Path = "/t",
            Method = "POST"
        });

        var client = await AuthedAsync(ctx);
        var resp = await client.GetAsync($"/api/apps/{AppId}/traces/{trace}");
        resp.EnsureSuccessStatusCode();

        var result = await resp.Content.ReadFromJsonAsync<TraceResponse>(Json);
        Assert.Equal(trace, result!.TraceId);
        Assert.Single(result.HttpEvents);
        Assert.Single(result.Exceptions);
        Assert.Equal("System.InvalidOperationException", result.Exceptions[0].Type);
        Assert.Empty(result.Spans);

        // A trace known only from OpenTelemetry spans: found by its W3C id in any case, spans by start time.
        const string otelTrace = "4bf92f3577b34da6a3ce929d0e0e4736";
        await ctx.Collection<SpanReadModel>(MongoCollections.Spans).InsertManyAsync([
            new SpanReadModel
            {
                Id = ObjectId.GenerateNewId(), AppId = AppId, TraceId = otelTrace, SpanId = "00f067aa0ba902b8",
                ParentSpanId = "00f067aa0ba902b7", Name = "SELECT orders", Kind = "client", Timestamp = now.AddMilliseconds(3),
                DurationMs = 4, Status = "error", Service = "orders",
                Attributes = new Dictionary<string, string> { ["db.system"] = "postgresql" }
            },
            new SpanReadModel
            {
                Id = ObjectId.GenerateNewId(), AppId = AppId, TraceId = otelTrace, SpanId = "00f067aa0ba902b7",
                Name = "GET /orders/{id}", Kind = "server", Timestamp = now, DurationMs = 12, Status = "ok", Service = "orders"
            },
            new SpanReadModel
            {
                Id = ObjectId.GenerateNewId(), AppId = "another-app", TraceId = otelTrace, SpanId = "00f067aa0ba902b9",
                Name = "not this app", Kind = "server", Timestamp = now, DurationMs = 1, Status = "ok"
            }
        ]);
        var otel = await client.GetFromJsonAsync<TraceResponse>($"/api/apps/{AppId}/traces/{otelTrace.ToUpperInvariant()}", Json);
        Assert.Empty(otel!.HttpEvents);
        Assert.Equal(["GET /orders/{id}", "SELECT orders"], otel.Spans.Select(x => x.Name));
        Assert.Equal("00f067aa0ba902b7", otel.Spans[1].ParentSpanId);
        Assert.Equal("postgresql", otel.Spans[1].Attributes!["db.system"]);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/apps/{AppId}/traces/0af7651916cd43dd8448eb211c80319c")).StatusCode);
    }

    [SkippableFact]
    public async Task Exceptions_group_by_type_and_app_frames_not_by_message()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        const string stack = """
               at Shop.Orders.OrderService.Load(Int32 id) in /src/OrderService.cs:line 41
               at Shop.Orders.OrdersController.Get(Int32 id) in /src/OrdersController.cs:line 12
               at Microsoft.AspNetCore.Mvc.Infrastructure.ActionMethodExecutor.Execute()
            """;
        ExceptionEventReadModel Occurrence(string message, string stackTrace, int ageSeconds) => new()
        {
            Id = ObjectId.GenerateNewId(), AppId = AppId, Timestamp = now.AddSeconds(-ageSeconds),
            Type = "System.InvalidOperationException", Message = message, StackTrace = stackTrace, TraceId = "t",
            IssueKey = IssueKey.Compute(AppId, "System.InvalidOperationException", message, stackTrace)
        };
        await ctx.Exceptions().InsertManyAsync(new[]
        {
            Occurrence("Order 41 not found", stack, 30),
            Occurrence("Order 42 not found", stack.Replace("line 41", "line 57"), 10),
            Occurrence("Order 43 not found", "", 5)
        });

        var client = await AuthedAsync(ctx);
        var page = await client.GetFromJsonAsync<Paged<ExceptionGroup>>($"/api/apps/{AppId}/exceptions{Window()}", Json);
        Assert.Equal(2, page!.Items.Count);
        var grouped = page.Items.Single(g => g.Count == 2);
        Assert.Equal("Order 42 not found", grouped.Message); // the latest occurrence's message
        Assert.True(IssueKey.IsWellFormed(grouped.GroupId));

        var detail = await client.GetFromJsonAsync<ExceptionGroupDetail>(
            $"/api/apps/{AppId}/exceptions/{grouped.GroupId}{Window()}", Json);
        Assert.Equal(2, detail!.Occurrences.Count);

        var patched = await client.PatchAsJsonAsync($"/api/apps/{AppId}/exceptions/{grouped.GroupId}",
            new { status = "resolved" });
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync(
            $"/api/apps/{AppId}/exceptions/{new string('0', 32)}", new { status = "resolved" })).StatusCode);
    }

    [SkippableFact]
    public async Task Http_list_returns_seeded_events()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        await ctx.Http().InsertManyAsync(new[]
        {
            Http("/x", "GET", 200, 5, now, "t1"),
            Http("/y", "GET", 404, 7, now, "t2")
        });

        var client = await AuthedAsync(ctx);
        var resp = await client.GetAsync($"/api/apps/{AppId}/http{Window()}");
        resp.EnsureSuccessStatusCode();

        var page = await resp.Content.ReadFromJsonAsync<Paged<HttpListItem>>(Json);
        Assert.Equal(2, page!.Items.Count);
        Assert.Null(page.NextCursor);
    }

    [SkippableFact]
    public async Task Requests_carry_user_and_tags_filter_by_them_and_sampled_ones_count_by_weight()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        var sampled = Http("/orders/1", "GET", 200, 5, now, "t1");
        sampled.User = new EventUser { Id = "u-7", Email = "ada@example.com" };
        sampled.Tags = new Dictionary<string, string> { ["tenant"] = "acme" };
        sampled.Weight = 4;
        await ctx.Http().InsertManyAsync(new[] { sampled, Http("/orders/2", "GET", 500, 7, now, "t2") });

        var client = await AuthedAsync(ctx);
        var byUser = await client.GetFromJsonAsync<Paged<HttpListItem>>($"/api/apps/{AppId}/http{Window()}&user=ada@example.com", Json);
        Assert.Equal("u-7", Assert.Single(byUser!.Items).User!.Id);
        var byTag = await client.GetFromJsonAsync<Paged<HttpListItem>>($"/api/apps/{AppId}/http{Window()}&tag=tenant:acme", Json);
        Assert.Equal("/orders/1", Assert.Single(byTag!.Items).Path);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.GetAsync($"/api/apps/{AppId}/http{Window()}&tag=$where:1")).StatusCode);

        var detail = await client.GetFromJsonAsync<HttpDetail>($"/api/apps/{AppId}/http/{sampled.Id}", Json);
        Assert.Equal("acme", detail!.Tags!["tenant"]);
        Assert.Equal(4, detail.Weight);

        // The sampled request stands for 4: 5 requests, 1 of them a 5xx.
        var overview = await client.GetFromJsonAsync<JsonElement>($"/api/apps/{AppId}/overview{Window()}", Json);
        var http = overview.GetProperty("http");
        Assert.Equal(5, http.GetProperty("count").GetInt64());
        Assert.Equal(0.2, http.GetProperty("errorRate5xx").GetDouble(), 3);
        var endpoints = await client.GetFromJsonAsync<List<EndpointAggregate>>($"/api/apps/{AppId}/endpoints{Window()}", Json);
        Assert.Equal(5, Assert.Single(endpoints!).Count);
    }

    [SkippableFact]
    public async Task Lists_export_as_csv_or_json_with_their_filters_across_pages()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        // More than one export page (1000 rows), plus a path a spreadsheet would run as a formula.
        var rows = Enumerable.Range(0, 1204).Select(i => Http($"/items/{i}", "GET", 200, 5, now.AddMilliseconds(-i), $"t{i}"))
            .Append(Http("=HYPERLINK(\"x\",\"y\")", "POST", 500, 9, now, "t-formula")).ToList();
        await ctx.Http().InsertManyAsync(rows);
        await ctx.Logs().InsertManyAsync([
            new LogEventReadModel { Id = ObjectId.GenerateNewId(), AppId = AppId, Timestamp = now, Level = "Error",
                Category = "Billing", Message = "Card, declined\nretry" },
            new LogEventReadModel { Id = ObjectId.GenerateNewId(), AppId = AppId, Timestamp = now, Level = "Information",
                Category = "Billing", Message = "ok" }
        ]);

        var client = await AuthedAsync(ctx);
        var csv = await client.GetAsync($"/api/apps/{AppId}/http/export{Window()}&format=csv");
        csv.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith($"requests-{AppId}-", csv.Content.Headers.ContentDisposition!.FileNameStar ?? csv.Content.Headers.ContentDisposition.FileName);
        var lines = (await csv.Content.ReadAsStringAsync()).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(1 + 1205, lines.Length);
        Assert.Contains("path", lines[0].Split(','));
        Assert.Contains(lines, l => l.Contains("\"'=HYPERLINK(\"\"x\"\",\"\"y\"\")\""));

        var json = await client.GetFromJsonAsync<List<HttpListItem>>($"/api/apps/{AppId}/http/export{Window()}&format=json&status=5xx", Json);
        Assert.Equal("POST", Assert.Single(json!).Method);

        var logs = await (await client.GetAsync($"/api/apps/{AppId}/logs/export{Window()}&minLevel=error")).Content.ReadAsStringAsync();
        Assert.Contains("\"Card, declined\nretry\"", logs);
        Assert.DoesNotContain(",ok,", logs);

        var exceptions = await client.GetAsync($"/api/apps/{AppId}/exceptions/export{Window()}&format=json");
        exceptions.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/apps/{AppId}/logs/export{Window()}&format=xml")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/apps/{AppId}/http/export{Window()}&tag=bad")).StatusCode);
    }

    [Fact]
    public void Csv_cells_are_quoted_and_formulas_defused()
    {
        Assert.Equal("plain", ExportEndpoints.Csv("plain"));
        Assert.Equal("\"a,b\"", ExportEndpoints.Csv("a,b"));
        Assert.Equal("\"say \"\"hi\"\"\"", ExportEndpoints.Csv("say \"hi\""));
        Assert.Equal("'@SUM(A1)", ExportEndpoints.Csv("@SUM(A1)"));
        Assert.Equal("-12.5", ExportEndpoints.Csv("-12.5"));
        Assert.Equal("2026-01-02T03:04:05.0000000+00:00",
            ExportEndpoints.Cell(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));
        Assert.Equal("{\"a\":\"b\"}", ExportEndpoints.Cell(new Dictionary<string, string> { ["a"] = "b" }));
        Assert.Equal("1.5", ExportEndpoints.Cell(1.5));
    }

    [SkippableFact]
    public async Task Logs_filter_by_level_category_text_trace_and_property()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        LogEventReadModel Log(string level, string category, string message, string? trace = null,
            Dictionary<string, string?>? props = null, int ageSeconds = 0) => new()
        {
            Id = ObjectId.GenerateNewId(), AppId = AppId, Timestamp = now.AddSeconds(-ageSeconds), Level = level,
            Category = category, Message = message, TraceId = trace, Properties = props
        };

        await ctx.Logs().InsertManyAsync([
            Log("Information", "Orders.Service", "Order 42 placed", "t-1", new() { ["OrderId"] = "42" }, 3),
            Log("Warning", "Orders.Service", "Order 43 is late", "t-2", new() { ["OrderId"] = "43" }, 2),
            Log("Error", "Billing.Gateway", "Payment GATEWAY timeout", "t-2", null, 1),
            Log("Debug", "Orders.Cache", "cache miss")
        ]);

        var client = await AuthedAsync(ctx);
        async Task<List<string>> Messages(string query)
        {
            var resp = await client.GetAsync($"/api/apps/{AppId}/logs{Window()}&{query}");
            resp.EnsureSuccessStatusCode();
            var page = await resp.Content.ReadFromJsonAsync<Paged<LogEntry>>(Json);
            return page!.Items.Select(i => i.Message).ToList();
        }

        Assert.Equal(["Payment GATEWAY timeout", "Order 43 is late"], await Messages("minLevel=warning"));
        Assert.Equal(["cache miss"], await Messages("level=Debug"));
        Assert.Equal(["Order 43 is late", "Order 42 placed"], await Messages("category=Orders.Service"));
        Assert.Equal(["Payment GATEWAY timeout"], await Messages("q=gateway"));
        Assert.Equal(["Payment GATEWAY timeout", "Order 43 is late"], await Messages("traceId=t-2"));
        Assert.Equal(["Order 42 placed"], await Messages("prop=OrderId%3D42"));

        var bad = await client.GetAsync($"/api/apps/{AppId}/logs{Window()}&prop=a.b%3D1");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var badLevel = await client.GetAsync($"/api/apps/{AppId}/logs{Window()}&minLevel=loud");
        Assert.Equal(HttpStatusCode.BadRequest, badLevel.StatusCode);
    }

    [SkippableFact]
    public async Task Http_detail_reads_bodies_from_http_bodies()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        var withBody = Http("/b", "POST", 200, 5, now, "tb");
        var withoutBody = Http("/n", "GET", 200, 5, now, "tn");
        await ctx.Http().InsertManyAsync(new[] { withBody, withoutBody });
        await ctx.Bodies().InsertOneAsync(new HttpBodyReadModel
        {
            Id = withBody.Id, AppId = AppId, Request = "{\"q\":1}", Response = "{\"ok\":true}"
        });

        var client = await AuthedAsync(ctx);
        var detail = await client.GetFromJsonAsync<HttpDetail>($"/api/apps/{AppId}/http/{withBody.Id}", Json);
        Assert.Equal("{\"q\":1}", detail!.RequestBody);
        Assert.Equal("{\"ok\":true}", detail.ResponseBody);

        var empty = await client.GetFromJsonAsync<HttpDetail>($"/api/apps/{AppId}/http/{withoutBody.Id}", Json);
        Assert.Null(empty!.RequestBody);
        Assert.Null(empty.ResponseBody);
    }

    [SkippableFact]
    public async Task Only_first_account_can_register_and_becomes_superadmin()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = ctx.Factory.CreateClient();

        var before = await client.GetFromJsonAsync<AuthStatusResponse>("/api/auth/status", Json);
        Assert.True(before!.RegistrationOpen);
        Assert.True(before.SetupRequired);

        await RegisterOperatorAsync(ctx);
        Assert.Equal("superadmin", (await ctx.UserAsync("operator@test.local"))!.Role);

        var after = await client.GetFromJsonAsync<AuthStatusResponse>("/api/auth/status", Json);
        Assert.False(after!.RegistrationOpen);
        Assert.False(after.SetupRequired);

        var second = await client.PostAsJsonAsync("/api/auth/register",
            new AuthRequest("second@test.local", "test-password"));
        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);
        Assert.Null(await ctx.UserAsync("second@test.local"));

        // Sign-in still works for the existing account.
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new AuthRequest("operator@test.local", "test-password"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [SkippableFact]
    public async Task AllowRegistration_keeps_registration_open_for_later_accounts()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext(allowRegistration: true);
        var client = ctx.Factory.CreateClient();

        await RegisterOperatorAsync(ctx);
        var status = await client.GetFromJsonAsync<AuthStatusResponse>("/api/auth/status", Json);
        Assert.True(status!.RegistrationOpen);
        Assert.False(status.SetupRequired);

        var second = await client.PostAsJsonAsync("/api/auth/register",
            new AuthRequest("second@test.local", "test-password"));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("viewer", (await ctx.UserAsync("second@test.local"))!.Role);
    }

    [SkippableFact]
    public async Task Deleting_an_app_revokes_its_keys_at_once_and_queues_the_cleanup()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = await AuthedAsync(ctx);

        var created = await client.PostAsJsonAsync("/api/apps", new { name = "orders", env = "prod" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var appId = (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("appId").GetString()!;

        // The operator has to type the app's name.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync($"/api/apps/{appId}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync($"/api/apps/{appId}?confirm=order")).StatusCode);

        var deleted = await client.DeleteAsync($"/api/apps/{appId}?confirm=orders");
        Assert.Equal(HttpStatusCode.Accepted, deleted.StatusCode);
        var job = await deleted.Content.ReadFromJsonAsync<JobView>(Json);
        Assert.Equal(JobTypes.AppDelete, job!.Type);

        // Its keys stop working at once; the app stays listed as deleting until the worker job finishes,
        // and its data is no longer readable. Asking again returns the same job.
        var store = ctx.Factory.Services.GetRequiredService<RegisteredAppStore>();
        Assert.True(store.ByAppId(appId)!.IsDeleting);
        Assert.All(store.ByAppId(appId)!.Keys, k => Assert.False(k.IsActive));
        var listed = await client.GetFromJsonAsync<List<AppSummary>>("/api/apps", Json);
        Assert.Equal(AppStatuses.Deleting, listed!.Single(a => a.AppId == appId).Status);
        Assert.Equal(job.Id, listed!.Single(a => a.AppId == appId).DeleteJob!.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/apps/{appId}/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/apps/{appId}/keys", null)).StatusCode);
        var again = await (await client.DeleteAsync($"/api/apps/{appId}?confirm=orders")).Content.ReadFromJsonAsync<JobView>(Json);
        Assert.Equal(job.Id, again!.Id);

        // Deleting an unknown app changes nothing, so nothing is announced.
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/apps/unknown?confirm=x")).StatusCode);

        var events = ctx.Factory.Published.Messages
            .Where(m => m.Exchange == RabbitMqSettings.AppRegistryExchangeName)
            .Select(m => Assert.IsType<AppRegistryChanged>(m.Message))
            .ToList();
        Assert.Collection(events,
            e => Assert.Equal((appId, AppRegistryChanges.AppCreated), (e.AppId, e.Change)),
            e => Assert.Equal((appId, AppRegistryChanges.AppDeleted), (e.AppId, e.Change)));
    }

    [SkippableFact]
    public async Task Keys_are_shown_once_and_can_be_rotated_without_stopping_the_app()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = await AuthedAsync(ctx);
        var store = ctx.Factory.Services.GetRequiredService<RegisteredAppStore>();

        var created = await (await client.PostAsJsonAsync("/api/apps", new { name = "orders", env = "prod" }))
            .Content.ReadFromJsonAsync<RegisterAppResponse>(Json);
        var firstKey = new Uri(created!.ConnectionString).UserInfo;
        Assert.StartsWith("mq_live_", firstKey);
        Assert.Equal("/ingest", new Uri(created.ConnectionString).AbsolutePath); // one port: <host>/ingest

        // Settings shows the same address and the shape of the string, without a key.
        var connection = await client.GetFromJsonAsync<JsonElement>("/api/connection");
        var ingestUrl = connection.GetProperty("ingestUrl").GetString()!;
        Assert.Equal(created.ConnectionString.Replace(firstKey + "@", ""), ingestUrl);
        Assert.Equal(created.ConnectionString.Replace(firstKey, ConnectionStrings.KeyPlaceholder),
            connection.GetProperty("connectionStringFormat").GetString());
        Assert.True(store.TryResolveKey(firstKey, out var resolved));
        Assert.Equal(created.AppId, resolved.AppId);

        // The list never carries a key, only its prefix.
        var listJson = await client.GetStringAsync($"/api/apps/{created.AppId}/keys");
        Assert.DoesNotContain(firstKey, listJson);
        Assert.Contains(firstKey[..IngestKeys.PrefixLength], listJson);

        // Rotate: a second key works alongside the first, then the first is revoked.
        var second = await (await client.PostAsync($"/api/apps/{created.AppId}/keys", null))
            .Content.ReadFromJsonAsync<CreatedKeyResponse>(Json);
        var secondKey = new Uri(second!.ConnectionString).UserInfo;
        Assert.True(store.TryResolveKey(secondKey, out _));
        Assert.True(store.TryResolveKey(firstKey, out _));

        var revoke = await client.DeleteAsync($"/api/apps/{created.AppId}/keys/{created.Key.KeyId}");
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        Assert.False(store.TryResolveKey(firstKey, out _));
        Assert.True(store.TryResolveKey(secondKey, out _));

        var keys = await client.GetFromJsonAsync<List<IngestKeyView>>($"/api/apps/{created.AppId}/keys", Json);
        Assert.Equal(2, keys!.Count);
        Assert.False(keys.Single(k => k.KeyId == created.Key.KeyId).Active);

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.DeleteAsync($"/api/apps/{created.AppId}/keys/unknown")).StatusCode);
        Assert.Contains(ctx.Factory.Published.Messages, m =>
            m.Message is AppRegistryChanged { Change: AppRegistryChanges.KeyRevoked });
    }

    [SkippableFact]
    public async Task Bodies_in_search_default_on_and_can_be_turned_off()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = await AuthedAsync(ctx);
        var appId = (await (await client.PostAsJsonAsync("/api/apps", new { name = "orders", env = "prod" }))
            .Content.ReadFromJsonAsync<RegisterAppResponse>(Json))!.AppId;

        Assert.True((await client.GetFromJsonAsync<SearchSettings>($"/api/apps/{appId}/search-settings", Json))!.IncludeBodies);
        var off = await client.PutAsJsonAsync($"/api/apps/{appId}/search-settings", new { includeBodies = false });
        Assert.False((await off.Content.ReadFromJsonAsync<SearchSettings>(Json))!.IncludeBodies);
        Assert.False(ctx.Factory.Services.GetRequiredService<RegisteredAppStore>().ByAppId(appId)!.IncludeBodiesInSearch);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync("/api/apps/nope/search-settings", new { includeBodies = true })).StatusCode);
    }

    [SkippableFact]
    public async Task Log_level_rules_are_validated_versioned_and_announced()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = await AuthedAsync(ctx);
        var appId = (await (await client.PostAsJsonAsync("/api/apps", new { name = "orders", env = "prod" }))
            .Content.ReadFromJsonAsync<RegisterAppResponse>(Json))!.AppId;

        var initial = await client.GetFromJsonAsync<LogLevelsResponse>($"/api/apps/{appId}/log-levels", Json);
        Assert.True(initial!.IsDefault);
        Assert.Equal(0, initial.Version);
        Assert.Contains(initial.Rules, r => r is { Category: "Microsoft", Level: "Warning" });

        // A trailing ".*" is dropped, levels are case-insensitive, and a missing default is added.
        var saved = await client.PutAsJsonAsync($"/api/apps/{appId}/log-levels",
            new { rules = new[] { new { category = "MyApp.Orders.*", level = "debug" }, new { category = "Microsoft", level = "None" } } });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var view = await saved.Content.ReadFromJsonAsync<LogLevelsResponse>(Json);
        Assert.False(view!.IsDefault);
        Assert.Equal(1, view.Version);
        Assert.Equal([("", "Information"), ("Microsoft", "None"), ("MyApp.Orders", "Debug")],
            view.Rules.Select(r => (r.Category, r.Level)));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/apps/{appId}/log-levels",
            new { rules = new[] { new { category = "My App", level = "Debug" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/apps/{appId}/log-levels",
            new { rules = new[] { new { category = "A", level = "Loud" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/apps/{appId}/log-levels",
            new { rules = new[] { new { category = "A", level = "Debug" }, new { category = "A.*", level = "Error" } } })).StatusCode);

        // The registry snapshot the ingest API serves to the SDK has the new rules.
        var store = ctx.Factory.Services.GetRequiredService<RegisteredAppStore>();
        Assert.Equal(1, store.ByAppId(appId)!.LogLevelsVersion);

        var reset = await (await client.DeleteAsync($"/api/apps/{appId}/log-levels"))
            .Content.ReadFromJsonAsync<LogLevelsResponse>(Json);
        Assert.True(reset!.IsDefault);
        Assert.Equal(2, reset.Version);

        Assert.Equal(2, ctx.Factory.Published.Messages.Count(m =>
            m.Message is AppRegistryChanged { Change: AppRegistryChanges.SettingsChanged }));
    }

    [SkippableFact]
    public async Task Retention_starts_from_the_defaults_and_a_change_queues_a_job()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = await AuthedAsync(ctx);

        var defaults = await client.GetFromJsonAsync<RetentionView>("/api/settings/retention-defaults", Json);
        Assert.Equal(new RetentionView(7, 30, 7, 7, 7), defaults);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/settings/retention-defaults",
            new RetentionView(14, 60, 7, 3, null))).StatusCode);

        // A new app without a retention of its own gets the (changed) defaults; one with its own keeps it.
        var plain = (await (await client.PostAsJsonAsync("/api/apps", new { name = "orders" }))
            .Content.ReadFromJsonAsync<RegisterAppResponse>(Json))!.AppId;
        var own = (await (await client.PostAsJsonAsync("/api/apps",
                new { name = "billing", retention = new RetentionView(1, 2, 3, 4, 5) }))
            .Content.ReadFromJsonAsync<RegisterAppResponse>(Json))!.AppId;
        Assert.Equal(new RetentionView(14, 60, 7, 3, null),
            (await client.GetFromJsonAsync<AppRetentionResponse>($"/api/apps/{plain}/retention", Json))!.Retention);
        Assert.Equal(new RetentionView(1, 2, 3, 4, 5),
            (await client.GetFromJsonAsync<AppRetentionResponse>($"/api/apps/{own}/retention", Json))!.Retention);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/apps/{own}/retention",
            new RetentionView(0, 2, 3, 4, 5))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/apps",
            new { name = "x", retention = new RetentionView(1, 2, 3, 4, 99999) })).StatusCode);

        // A change queues a job for the stored data and tells the worker; the same retention again does not.
        var changed = await (await client.PutAsJsonAsync($"/api/apps/{own}/retention", new RetentionView(1, null, 3, 4, 5)))
            .Content.ReadFromJsonAsync<AppRetentionResponse>(Json);
        Assert.Equal(new RetentionView(1, null, 3, 4, 5), changed!.Retention);
        Assert.Equal(JobTypes.RetentionApply, changed.Job!.Type);
        Assert.Equal(JobStatuses.Queued, changed.Job.Status);
        Assert.Equal(JobStatuses.Queued,
            (await client.GetFromJsonAsync<JobView>($"/api/jobs/{changed.Job.Id}", Json))!.Status);
        var store = ctx.Factory.Services.GetRequiredService<RegisteredAppStore>();
        Assert.Null(store.ByAppId(own)!.Retention.ExceptionDays);

        var same = await (await client.PutAsJsonAsync($"/api/apps/{own}/retention", new RetentionView(1, null, 3, 4, 5)))
            .Content.ReadFromJsonAsync<AppRetentionResponse>(Json);
        Assert.Null(same!.Job);
        Assert.Single(ctx.Factory.Published.Messages, m =>
            m.Message is AppRegistryChanged { Change: AppRegistryChanges.SettingsChanged } e && e.AppId == own);
    }

    [SkippableFact]
    public async Task Storage_lists_each_app_with_its_retention_and_document_counts()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        await ctx.Http().InsertManyAsync([Http("/a", "GET", 200, 5, now, "t1"), Http("/b", "GET", 200, 5, now, "t2")]);
        await ctx.Logs().InsertOneAsync(new LogEventReadModel
        {
            Id = ObjectId.GenerateNewId(), AppId = AppId, Timestamp = now, Level = "Information", Category = "A", Message = "m"
        });

        var client = await AuthedAsync(ctx);
        var storage = await client.GetFromJsonAsync<StorageResponse>("/api/storage", Json);

        var row = Assert.Single(storage!.Apps, a => a.AppId == AppId);
        Assert.Equal(3, row.MongoDocs);
        Assert.True(row.MongoBytes > 0);
        Assert.Equal(new RetentionView(7, 30, 7, 7, 7), storage.Defaults);
        Assert.False(storage.SearchAvailable); // no Elasticsearch in this test: the Mongo side still shows
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/admin/retention")).StatusCode);
    }

    [SkippableFact]
    public async Task Viewer_can_read_but_not_change_anything()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext(allowRegistration: true);
        await AuthedAsync(ctx); // the first account (superadmin) and the test app

        var viewer = ctx.Factory.CreateClient();
        (await viewer.PostAsJsonAsync("/api/auth/register", new AuthRequest("viewer@test.local", "test-password")))
            .EnsureSuccessStatusCode();

        var me = await viewer.GetFromJsonAsync<MeResponse>("/api/auth/me", Json);
        Assert.Equal("viewer", me!.Role);

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/apps")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/apps/{AppId}/keys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.PostAsJsonAsync("/api/apps", new { name = "x", env = "prod" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/apps/{AppId}/keys", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"/api/apps/{AppId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.PostAsJsonAsync("/api/alerts/rules", new { name = "r" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync("/api/alerts/rules/x")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync("/api/alerts/channels/x")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/apps/{AppId}/alerts/rules")).StatusCode);
    }

    [SkippableFact]
    public async Task Audit_log_records_sign_ins_accounts_apps_keys_retention_and_secret_reveals_for_superadmins()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var admin = await AuthedAsync(ctx); // operator@test.local registers: auth.registered

        var anon = ctx.Factory.CreateClient();
        await anon.PostAsJsonAsync("/api/auth/login", new AuthRequest("operator@test.local", "wrong-password"));
        await anon.PostAsJsonAsync("/api/auth/login", new AuthRequest("nobody@test.local", "wrong-password"));
        (await anon.PostAsJsonAsync("/api/auth/login", new AuthRequest("operator@test.local", "test-password")))
            .EnsureSuccessStatusCode();
        await anon.PostAsync("/api/auth/logout", null);

        var link = (await (await admin.PostAsJsonAsync("/api/users/invites", new { email = "v@test.local", role = "viewer" }))
            .Content.ReadFromJsonAsync<CreatedLinkResponse>(Json))!;
        var viewer = ctx.Factory.CreateClient();
        (await viewer.PostAsJsonAsync($"/api/auth/invites/{link.Token}/accept", new { password = "viewer-password" }))
            .EnsureSuccessStatusCode();
        await admin.PatchAsJsonAsync("/api/users/v@test.local", new { role = "admin" });
        await admin.PatchAsJsonAsync("/api/users/v@test.local", new { role = "viewer" });

        var app = (await (await admin.PostAsJsonAsync("/api/apps", new { name = "audited", env = "prod" }))
            .Content.ReadFromJsonAsync<RegisterAppResponse>(Json))!;
        await admin.DeleteAsync($"/api/apps/{app.AppId}/keys/{app.Key.KeyId}");
        await admin.PutAsJsonAsync($"/api/apps/{app.AppId}/retention", new RetentionView(14, 30, 7, 7, 7));

        var all = await admin.GetFromJsonAsync<Paged<AuditEntryView>>($"/api/system/audit{Window()}&limit=100", Json);
        var actions = all!.Items.Select(e => e.Action).ToList();
        foreach (var expected in new[]
                 {
                     AuditActions.Registered, AuditActions.LoginFailed, AuditActions.Login, AuditActions.Logout,
                     AuditActions.UserInvited, AuditActions.InviteAccepted, AuditActions.RoleChanged,
                     AuditActions.AppCreated, AuditActions.KeyRevoked, AuditActions.RetentionChanged
                 })
            Assert.Contains(expected, actions);

        var failures = all.Items.Where(e => e.Action == AuditActions.LoginFailed).ToList();
        Assert.Contains(failures, f => f.Actor == "operator@test.local" && f.Details!["reason"] == "wrong password");
        Assert.Contains(failures, f => f.Actor == null && f.Target == "nobody@test.local");
        var retention = Assert.Single(all.Items, e => e.Action == AuditActions.RetentionChanged);
        Assert.Equal("7 days → 14 days", retention.Details!["Http"]);
        Assert.Equal("operator@test.local", retention.Actor);

        var roleChanges = await admin.GetFromJsonAsync<Paged<AuditEntryView>>(
            $"/api/system/audit{Window()}&action=user.role_changed", Json);
        Assert.Equal(2, roleChanges!.Items.Count);
        Assert.Equal("admin", roleChanges.Items[0].Details!["from"]); // newest first
        var byViewer = await admin.GetFromJsonAsync<Paged<AuditEntryView>>($"/api/system/audit{Window()}&actor=v@test.local", Json);
        Assert.Equal(AuditActions.InviteAccepted, Assert.Single(byViewer!.Items).Action);
        var userGroup = await admin.GetFromJsonAsync<Paged<AuditEntryView>>($"/api/system/audit{Window()}&action=user", Json);
        Assert.All(userGroup!.Items, e => Assert.StartsWith("user.", e.Action));

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/system/audit{Window()}")).StatusCode);

        var stored = await ctx.Raw(AuditLog.CollectionName).Find(FilterDefinition<BsonDocument>.Empty).FirstAsync();
        Assert.Equal(stored["At"].ToUniversalTime().AddDays(365), stored["ExpireAt"].ToUniversalTime());
    }

    [SkippableFact]
    public async Task Api_tokens_authenticate_scripts_with_the_owners_role_or_read_only_and_can_be_revoked()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var admin = await AuthedAsync(ctx); // operator@test.local, superadmin

        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/auth/tokens", new { name = "ci", expiresInDays = 7 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/auth/tokens", new { name = " " })).StatusCode);

        var full = (await (await admin.PostAsJsonAsync("/api/auth/tokens", new { name = "deploy script", expiresInDays = 90 }))
            .Content.ReadFromJsonAsync<CreatedApiTokenResponse>(Json))!;
        var readOnly = (await (await admin.PostAsJsonAsync("/api/auth/tokens", new { name = "grafana", readOnly = true }))
            .Content.ReadFromJsonAsync<CreatedApiTokenResponse>(Json))!;
        Assert.StartsWith("mq_pat_", full.Token);
        Assert.Null(readOnly.Info.ExpiresAt);
        Assert.InRange(full.Info.ExpiresAt!.Value, DateTime.UtcNow.AddDays(89), DateTime.UtcNow.AddDays(91));

        HttpClient Bearer(string token)
        {
            var c = ctx.Factory.CreateClient();
            c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            return c;
        }

        var script = Bearer(full.Token);
        var reader = Bearer(readOnly.Token);

        // The full token acts as its owner (a superadmin), the read-only one as a viewer that cannot write.
        Assert.Equal("superadmin", (await script.GetFromJsonAsync<MeResponse>("/api/auth/me", Json))!.Role);
        Assert.Equal("viewer", (await reader.GetFromJsonAsync<MeResponse>("/api/auth/me", Json))!.Role);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/apps")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reader.PostAsJsonAsync("/api/apps", new { name = "nope", env = "prod" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync($"/api/system/audit{Window()}")).StatusCode);
        (await script.PostAsJsonAsync("/api/apps", new { name = "by-script", env = "prod" })).EnsureSuccessStatusCode();

        // A token cannot manage tokens, sessions or the password.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await script.PostAsJsonAsync("/api/auth/tokens", new { name = "more" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await script.GetAsync("/api/auth/sessions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer("mq_pat_nope").GetAsync("/api/apps")).StatusCode);

        // The list shows names and last use, never the value.
        var listJson = await admin.GetStringAsync("/api/auth/tokens");
        Assert.DoesNotContain(full.Token, listJson);
        var list = JsonSerializer.Deserialize<List<ApiTokenView>>(listJson, Json)!;
        Assert.Equal(2, list.Count);
        Assert.NotNull(list.Single(t => t.Name == "deploy script").LastUsedAt);
        var storedTokens = await ctx.Raw(ApiTokenStore.CollectionName).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Assert.All(storedTokens, d => Assert.DoesNotContain(full.Token, d.ToJson()));

        // Writes made with a token say so in the audit log.
        var audit = await admin.GetFromJsonAsync<Paged<AuditEntryView>>(
            $"/api/system/audit{Window()}&action=app.created", Json);
        Assert.Equal("API token \"deploy script\"", Assert.Single(audit!.Items).Details!["via"]);
        var created = await admin.GetFromJsonAsync<Paged<AuditEntryView>>(
            $"/api/system/audit{Window()}&action=auth.token_created", Json);
        Assert.Equal(2, created!.Items.Count);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/auth/tokens/{full.Info.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await script.GetAsync("/api/apps")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/auth/tokens/{full.Info.Id}")).StatusCode);

        // A deleted account's tokens go with it.
        var link = (await (await admin.PostAsJsonAsync("/api/users/invites", new { email = "bot@test.local", role = "admin" }))
            .Content.ReadFromJsonAsync<CreatedLinkResponse>(Json))!;
        var bot = ctx.Factory.CreateClient();
        (await bot.PostAsJsonAsync($"/api/auth/invites/{link.Token}/accept", new { password = "bot-password" }))
            .EnsureSuccessStatusCode();
        var botToken = (await (await bot.PostAsJsonAsync("/api/auth/tokens", new { name = "bot" }))
            .Content.ReadFromJsonAsync<CreatedApiTokenResponse>(Json))!;
        Assert.Equal(HttpStatusCode.OK, (await Bearer(botToken.Token).GetAsync("/api/apps")).StatusCode);
        await admin.DeleteAsync("/api/users/bot@test.local");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(botToken.Token).GetAsync("/api/apps")).StatusCode);
        Assert.Equal(1, await ctx.Raw(ApiTokenStore.CollectionName).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [SkippableFact]
    public async Task Uptime_checks_and_slos_are_managed_by_admins_and_report_uptime_budget_and_burn()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var admin = await AuthedAsync(ctx);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/apps/{AppId}/uptime",
            new { name = "Home", url = "ftp://x", intervalSeconds = 60 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/apps/{AppId}/uptime",
            new { name = "Home", url = "https://shop.test", intervalSeconds = 30 })).StatusCode);
        var check = (await (await admin.PostAsJsonAsync($"/api/apps/{AppId}/uptime",
                new { name = "Home", url = "https://shop.test/health", intervalSeconds = 120, keyword = "ok" }))
            .Content.ReadFromJsonAsync<UptimeCheckView>(Json))!;
        Assert.Equal(("pending", 200, 399), (check.Status, check.ExpectedStatusMin, check.ExpectedStatusMax));

        // Four runs in the last day, one failed; one closed outage.
        var now = DateTime.UtcNow;
        await ctx.Collection<UptimeResultDocument>(UptimeStore.Results).InsertManyAsync(Enumerable.Range(0, 4).Select(i =>
            new UptimeResultDocument
            {
                Id = ObjectId.GenerateNewId(), CheckId = check.Id, AppId = AppId, At = now.AddMinutes(-i * 2),
                Up = i != 1, StatusCode = i != 1 ? 200 : 503, LatencyMs = 50 + i
            }));
        await ctx.Collection<UptimeOutageDocument>(UptimeStore.Outages).InsertOneAsync(new UptimeOutageDocument
        {
            Id = ObjectId.GenerateNewId(), CheckId = check.Id, AppId = AppId, StartedAt = now.AddMinutes(-2),
            EndedAt = now.AddMinutes(-1), Reason = "Status 503"
        });
        var listed = Assert.Single((await admin.GetFromJsonAsync<List<UptimeCheckView>>($"/api/apps/{AppId}/uptime", Json))!);
        Assert.Equal((75.0, 75.0), (listed.Uptime24h, listed.Uptime30d));
        var history = (await admin.GetFromJsonAsync<UptimeHistoryResponse>($"/api/apps/{AppId}/uptime/{check.Id}/history", Json))!;
        Assert.Equal(4, history.Runs.Count);
        Assert.Equal("Status 503", Assert.Single(history.Outages).Reason);

        // SLOs over the minute rollups: 1000 requests in the last hour, 2 of them 5xx, 10 slower than 300 ms.
        var hist = new BsonDocument { { LatencyHistogram.Index(100).ToString(), 988 }, { LatencyHistogram.Index(900).ToString(), 10 } };
        var minute = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc).AddMinutes(-3);
        await ctx.Raw(HttpRollups.Minute).InsertManyAsync(
        [
            new BsonDocument { { "_id", "a" }, { "AppId", AppId }, { "Route", "/orders" }, { "Method", "GET" },
                { "StatusClass", 2 }, { "T", minute }, { "Count", 998.0 }, { "H", hist } },
            new BsonDocument { { "_id", "b" }, { "AppId", AppId }, { "Route", "/orders" }, { "Method", "GET" },
                { "StatusClass", 5 }, { "T", minute }, { "Count", 2.0 },
                { "H", new BsonDocument(LatencyHistogram.Index(100).ToString(), 2) } }
        ]);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/apps/{AppId}/slos",
            new { name = "Fast", kind = "latency", objectivePercent = 99 })).StatusCode);
        var availability = (await (await admin.PostAsJsonAsync($"/api/apps/{AppId}/slos",
                new { name = "Available", kind = "availability", objectivePercent = 99.9, windowDays = 30 }))
            .Content.ReadFromJsonAsync<SloView>(Json))!;
        Assert.Equal((1000.0, 2.0), (availability.Requests, availability.BadRequests));
        Assert.Equal(99.8, availability.CompliancePercent!.Value, 3);
        Assert.Equal(-100, availability.BudgetRemainingPercent!.Value, 3); // twice the allowed 0.1 %
        Assert.Equal(2, availability.BurnRate1h!.Value, 3);

        var latency = (await (await admin.PostAsJsonAsync($"/api/apps/{AppId}/slos",
                new { name = "Fast", kind = "latency", objectivePercent = 98, latencyMs = 300, windowDays = 7 }))
            .Content.ReadFromJsonAsync<SloView>(Json))!;
        Assert.Equal(10.0, latency.BadRequests);
        Assert.Equal(50, latency.BudgetRemainingPercent!.Value, 3); // 1 % of the allowed 2 %

        var detail = (await admin.GetFromJsonAsync<SloView>($"/api/apps/{AppId}/slos/{latency.Id}", Json))!;
        var point = Assert.Single(detail.Series!);
        Assert.Equal(1000, point.Requests);

        // Viewers read but cannot change them.
        var link = (await (await admin.PostAsJsonAsync("/api/users/invites", new { email = "v@test.local", role = "viewer" }))
            .Content.ReadFromJsonAsync<CreatedLinkResponse>(Json))!;
        var viewer = ctx.Factory.CreateClient();
        (await viewer.PostAsJsonAsync($"/api/auth/invites/{link.Token}/accept", new { password = "viewer-password" }))
            .EnsureSuccessStatusCode();
        Assert.Equal(2, (await viewer.GetFromJsonAsync<List<SloView>>($"/api/apps/{AppId}/slos", Json))!.Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"/api/apps/{AppId}/uptime/{check.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/apps/{AppId}/uptime/{check.Id}")).StatusCode);
        Assert.Equal(0, await ctx.Raw(UptimeStore.Results).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/apps/{AppId}/slos/{latency.Id}")).StatusCode);
    }

    [SkippableFact]
    public async Task Invite_link_creates_an_account_once_and_the_last_superadmin_is_protected()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var admin = await AuthedAsync(ctx); // operator@test.local, superadmin

        var created = await admin.PostAsJsonAsync("/api/users/invites", new { email = "New@Test.local", role = "admin" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var link = (await created.Content.ReadFromJsonAsync<CreatedLinkResponse>(Json))!;
        Assert.Equal("new@test.local", link.Email);

        var anon = ctx.Factory.CreateClient();
        var info = await anon.GetFromJsonAsync<InviteInfoResponse>($"/api/auth/invites/{link.Token}", Json);
        Assert.Equal("admin", info!.Role);

        var listed = await admin.GetFromJsonAsync<UsersResponse>("/api/users", Json);
        Assert.Single(listed!.Invites);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await anon.PostAsJsonAsync($"/api/auth/invites/{link.Token}/accept", new { password = "short" })).StatusCode);
        var newcomer = ctx.Factory.CreateClient();
        var accepted = await newcomer.PostAsJsonAsync($"/api/auth/invites/{link.Token}/accept",
            new { password = "new-password" });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await anon.PostAsJsonAsync($"/api/auth/invites/{link.Token}/accept", new { password = "new-password" }))
            .StatusCode);
        Assert.Equal("admin", (await ctx.UserAsync("new@test.local"))!.Role);

        // An admin is not a superadmin: the user list is closed to them.
        Assert.Equal(HttpStatusCode.Forbidden, (await newcomer.GetAsync("/api/users")).StatusCode);

        // The only superadmin cannot demote or deactivate themself.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PatchAsJsonAsync("/api/users/operator@test.local",
            new { role = "admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PatchAsJsonAsync("/api/users/operator@test.local",
            new { disabled = true })).StatusCode);

        // Deactivating signs the account out at once; deleting removes it.
        Assert.Equal(HttpStatusCode.OK,
            (await admin.PatchAsJsonAsync("/api/users/new@test.local", new { disabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await newcomer.GetAsync("/api/apps")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anon.PostAsJsonAsync("/api/auth/login",
            new AuthRequest("new@test.local", "new-password"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/users/new@test.local")).StatusCode);
        Assert.Null(await ctx.UserAsync("new@test.local"));
    }

    [SkippableFact]
    public async Task Password_change_and_reset_link_end_other_sessions()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var first = await AuthedAsync(ctx);

        // A second browser of the same operator.
        var anon = ctx.Factory.CreateClient();
        var second = ctx.Factory.CreateClient();
        (await second.PostAsJsonAsync("/api/auth/login", new AuthRequest("operator@test.local", "test-password")))
            .EnsureSuccessStatusCode();

        var sessions = await first.GetFromJsonAsync<List<SessionView>>("/api/auth/sessions", Json);
        Assert.Equal(2, sessions!.Count);
        Assert.Single(sessions, s => s.Current);

        Assert.Equal(HttpStatusCode.BadRequest, (await first.PostAsJsonAsync("/api/auth/password",
            new { currentPassword = "wrong-password", newPassword = "changed-password" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await first.PostAsJsonAsync("/api/auth/password",
            new { currentPassword = "test-password", newPassword = "changed-password" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/api/apps")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/apps")).StatusCode);

        // Forgotten password: the superadmin makes a 1-hour link; using it signs out everything else.
        var made = await first.PostAsync("/api/users/operator@test.local/reset-link", null);
        var link = (await made.Content.ReadFromJsonAsync<CreatedLinkResponse>(Json))!;
        Assert.Equal("password-reset", link.Kind);
        Assert.True(link.ExpiresAt < DateTime.UtcNow.AddHours(1.1));
        var third = ctx.Factory.CreateClient();
        var reset = await third.PostAsJsonAsync($"/api/auth/invites/{link.Token}/accept", new { password = "reset-password" });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/apps")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.PostAsJsonAsync("/api/auth/login",
            new AuthRequest("operator@test.local", "reset-password"))).StatusCode);

        // Sign out everywhere ends the calling session too.
        Assert.Equal(HttpStatusCode.NoContent, (await third.DeleteAsync("/api/auth/sessions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await third.GetAsync("/api/apps")).StatusCode);
    }

    [SkippableFact]
    public async Task Sessions_end_after_a_day_idle_and_a_week_at_most_and_activity_slides_the_expiry()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = await AuthedAsync(ctx);
        var sessions = ctx.Sessions();
        var session = await sessions.Find(FilterDefinition<OperatorSessionDocument>.Empty).SingleAsync();
        Assert.InRange(session.ExpiresAt - session.CreatedAt, TimeSpan.FromHours(23.9), TimeSpan.FromHours(24.1));

        // Active 2 minutes ago: the next request moves the expiry 24h past now.
        var lastSeen = DateTime.UtcNow.AddMinutes(-2);
        await sessions.UpdateOneAsync(s => s.Id == session.Id, Builders<OperatorSessionDocument>.Update
            .Set(s => s.LastSeenAt, lastSeen).Set(s => s.ExpiresAt, lastSeen.AddHours(24)));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/apps")).StatusCode);
        var slid = await sessions.Find(s => s.Id == session.Id).SingleAsync();
        Assert.True(slid.ExpiresAt > DateTime.UtcNow.AddHours(23.9));

        // Signed in 6 days 23 hours ago: activity cannot push it past 7 days.
        var created = DateTime.UtcNow.AddDays(-7).AddHours(1);
        await sessions.UpdateOneAsync(s => s.Id == session.Id, Builders<OperatorSessionDocument>.Update
            .Set(s => s.CreatedAt, created).Set(s => s.LastSeenAt, lastSeen));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/apps")).StatusCode);
        var capped = await sessions.Find(s => s.Id == session.Id).SingleAsync();
        Assert.True(capped.ExpiresAt <= created.AddDays(7).AddSeconds(1));

        // Idle past its expiry: rejected.
        await sessions.UpdateOneAsync(s => s.Id == session.Id,
            Builders<OperatorSessionDocument>.Update.Set(s => s.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/apps")).StatusCode);
    }

    [SkippableFact]
    public async Task Sign_in_is_throttled_and_locks_after_ten_wrong_passwords()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        await AuthedAsync(ctx); // operator@test.local
        var anon = ctx.Factory.CreateClient();

        // Five attempts a minute per client and email; the sixth waits.
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/auth/login",
                new AuthRequest("nobody@test.local", "wrong-password"))).StatusCode);
        var throttled = await anon.PostAsJsonAsync("/api/auth/login", new AuthRequest("nobody@test.local", "wrong-password"));
        Assert.Equal((HttpStatusCode)429, throttled.StatusCode);
        Assert.NotNull(throttled.Headers.RetryAfter);

        // The tenth wrong password in a row locks the account for 15 minutes, even for the right password.
        await ctx.Users().UpdateOneAsync(u => u.Email == "operator@test.local",
            Builders<OperatorUserDocument>.Update.Set(u => u.FailedLogins, 9));
        Assert.Equal((HttpStatusCode)429, (await anon.PostAsJsonAsync("/api/auth/login",
            new AuthRequest("operator@test.local", "wrong-password"))).StatusCode);
        Assert.Equal((HttpStatusCode)429, (await anon.PostAsJsonAsync("/api/auth/login",
            new AuthRequest("operator@test.local", "test-password"))).StatusCode);
        var locked = await ctx.UserAsync("operator@test.local");
        Assert.True(locked!.LockedUntil > DateTime.UtcNow.AddMinutes(14));

        // Once the lock has passed, the right password works and clears the count.
        await ctx.Users().UpdateOneAsync(u => u.Email == "operator@test.local",
            Builders<OperatorUserDocument>.Update.Set(u => u.LockedUntil, DateTime.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.OK, (await anon.PostAsJsonAsync("/api/auth/login",
            new AuthRequest("operator@test.local", "test-password"))).StatusCode);
        Assert.Null((await ctx.UserAsync("operator@test.local"))!.LockedUntil);
    }

    [SkippableFact]
    public async Task Session_is_an_httpOnly_strict_cookie_and_cross_site_writes_are_refused()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var anon = ctx.Factory.CreateClient();

        var reg = await anon.PostAsJsonAsync("/api/auth/register", new AuthRequest("operator@test.local", "test-password"));
        var cookie = Assert.Single(reg.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("mq_session=", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mq_op_", await reg.Content.ReadAsStringAsync()); // never in the body

        var crossSite = new HttpRequestMessage(HttpMethod.Post, "/api/apps")
            { Content = JsonContent.Create(new { name = "x", env = "prod" }) };
        crossSite.Headers.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await anon.SendAsync(crossSite)).StatusCode);

        var sameSite = new HttpRequestMessage(HttpMethod.Post, "/api/apps")
            { Content = JsonContent.Create(new { name = "same-site", env = "prod" }) };
        sameSite.Headers.Add("Origin", "http://localhost:3000");
        Assert.Equal(HttpStatusCode.Created, (await anon.SendAsync(sameSite)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await anon.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/apps")).StatusCode);
    }

    [SkippableFact]
    public async Task Channel_secrets_are_encrypted_at_rest_masked_by_default_and_shown_to_admins()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext(allowRegistration: true);
        var admin = await AuthedAsync(ctx);

        var created = await admin.PostAsJsonAsync("/api/alerts/channels", new
        {
            type = "webhook", name = "hook",
            config = new
            {
                url = "https://example.com/hook", secret = "signing-secret-1234",
                headers = new Dictionary<string, string> { ["Authorization"] = "Bearer header-token-9876" }
            }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var channel = (await created.Content.ReadFromJsonAsync<ChannelView>(Json))!;
        Assert.Equal("••••1234", channel.Config.Secret);
        Assert.Equal("••••9876", channel.Config.Headers!["Authorization"]);

        var raw = await ctx.Raw("alert_channels").Find(new BsonDocument("_id", channel.Id)).SingleAsync();
        Assert.StartsWith("enc:v1:", raw["Config"]["Secret"].AsString);
        Assert.StartsWith("enc:v1:", raw["Config"]["Headers"]["Authorization"].AsString);
        Assert.DoesNotContain("signing-secret", raw.ToJson());

        // Saving the form with the masked values unchanged keeps the real ones.
        var renamed = await admin.PutAsJsonAsync($"/api/alerts/channels/{channel.Id}", new
        {
            name = "hook 2",
            config = new { secret = "••••1234", headers = new Dictionary<string, string> { ["Authorization"] = "••••9876" } }
        });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var secrets = await admin.GetFromJsonAsync<ChannelSecretsView>($"/api/alerts/channels/{channel.Id}/secrets", Json);
        Assert.Equal("signing-secret-1234", secrets!.Secret);
        Assert.Equal("Bearer header-token-9876", secrets.Headers!["Authorization"]);

        var viewer = ctx.Factory.CreateClient();
        (await viewer.PostAsJsonAsync("/api/auth/register", new AuthRequest("viewer@test.local", "test-password")))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/alerts/channels/{channel.Id}/secrets")).StatusCode);
    }

    [SkippableFact]
    public async Task Too_long_fields_are_rejected_with_per_field_errors()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext();
        var client = await AuthedAsync(ctx);

        var app = await client.PostAsJsonAsync("/api/apps", new { name = new string('a', 101), env = "prod" });
        Assert.Equal(HttpStatusCode.BadRequest, app.StatusCode);
        var problem = await app.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Contains(problem.GetProperty("errors").EnumerateObject(),
            e => e.Name.Equals("Name", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsJsonAsync("/api/apps", new { name = new string('a', 100), env = "prod" })).StatusCode);

        var comment = await client.PostAsJsonAsync($"/api/apps/{AppId}/exceptions/x/comments",
            new { text = new string('c', 5001) });
        Assert.Equal(HttpStatusCode.BadRequest, comment.StatusCode);

        var hook = await client.PostAsJsonAsync("/api/alerts/channels", new
        {
            type = "webhook", name = "h", config = new { url = "https://example.com/" + new string('u', 2048) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, hook.StatusCode);
    }

    [SkippableFact]
    public async Task Dead_letters_are_admin_only_and_report_a_missing_broker()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext(allowRegistration: true);
        var admin = await AuthedAsync(ctx);

        // No RabbitMQ in the test host: the endpoint answers 503 rather than failing.
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await admin.GetAsync("/api/system/dead-letters")).StatusCode);

        var viewer = ctx.Factory.CreateClient();
        (await viewer.PostAsJsonAsync("/api/auth/register", new AuthRequest("viewer@test.local", "test-password")))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/system/dead-letters")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.PostAsync("/api/system/dead-letters/batch-logs.dlq/requeue", null)).StatusCode);
    }

    [SkippableFact]
    public async Task System_logs_hold_the_services_own_entries_for_superadmins()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext(allowRegistration: true);
        var superadmin = await RegisterOperatorAsync(ctx);
        (await superadmin.PostAsJsonAsync("/api/apps", new { name = "orders", env = "prod" })).EnsureSuccessStatusCode();

        var window = $"from={DateTimeOffset.UtcNow.AddMinutes(-5):O}&to={DateTimeOffset.UtcNow.AddMinutes(1):O}";
        JsonElement entry = default;
        for (var i = 0; i < 50 && entry.ValueKind == JsonValueKind.Undefined; i++)
        {
            var page = await superadmin.GetFromJsonAsync<JsonElement>(
                $"/api/system/logs?{window.Replace("+", "%2B")}&service=query-api&minLevel=Information&q=registered%20app");
            var items = page.GetProperty("items");
            if (items.GetArrayLength() > 0) entry = items[0];
            else await Task.Delay(200);
        }

        Assert.NotEqual(JsonValueKind.Undefined, entry.ValueKind);
        Assert.Equal("query-api", entry.GetProperty("service").GetString());
        Assert.Equal("Information", entry.GetProperty("level").GetString());
        Assert.Contains("orders", entry.GetProperty("message").GetString());

        var errorsOnly = await superadmin.GetFromJsonAsync<JsonElement>(
            $"/api/system/logs?{window.Replace("+", "%2B")}&minLevel=Error&q=registered%20app");
        Assert.Equal(0, errorsOnly.GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await superadmin.GetAsync($"/api/system/logs?{window.Replace("+", "%2B")}&service=kibana")).StatusCode);

        var viewer = ctx.Factory.CreateClient();
        (await viewer.PostAsJsonAsync("/api/auth/register", new AuthRequest("viewer@test.local", "test-password")))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/system/logs?{window}")).StatusCode);
    }

    [SkippableFact]
    public async Task A_dashboard_error_reported_by_any_operator_lands_in_system_logs()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext(allowRegistration: true);
        var superadmin = await RegisterOperatorAsync(ctx);
        var viewer = ctx.Factory.CreateClient();
        (await viewer.PostAsJsonAsync("/api/auth/register", new AuthRequest("viewer@test.local", "test-password")))
            .EnsureSuccessStatusCode();

        var reported = await viewer.PostAsJsonAsync("/api/client-errors", new
        {
            message = "Cannot read properties of undefined (reading 'p95')",
            name = "TypeError",
            stack = "TypeError: Cannot read properties of undefined\n    at OverviewPage (OverviewPage.tsx:42)",
            componentStack = "\n    at OverviewPage\n    at ErrorBoundary",
            path = "/apps/orders/overview",
            release = "1.4.0"
        });
        Assert.Equal(HttpStatusCode.Accepted, reported.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await viewer.PostAsJsonAsync("/api/client-errors", new { message = " " })).StatusCode);

        var window = $"from={DateTimeOffset.UtcNow.AddMinutes(-5):O}&to={DateTimeOffset.UtcNow.AddMinutes(1):O}"
            .Replace("+", "%2B");
        JsonElement entry = default;
        for (var i = 0; i < 50 && entry.ValueKind == JsonValueKind.Undefined; i++)
        {
            var page = await superadmin.GetFromJsonAsync<JsonElement>($"/api/system/logs?{window}&service=dashboard");
            var items = page.GetProperty("items");
            if (items.GetArrayLength() > 0) entry = items[0];
            else await Task.Delay(200);
        }

        Assert.NotEqual(JsonValueKind.Undefined, entry.ValueKind);
        Assert.Equal("Error", entry.GetProperty("level").GetString());
        Assert.Equal("viewer@test.local", entry.GetProperty("instance").GetString());
        Assert.Equal("/apps/orders/overview", entry.GetProperty("category").GetString());
        Assert.Equal("TypeError", entry.GetProperty("exceptionType").GetString());
        Assert.Contains("OverviewPage.tsx:42", entry.GetProperty("exception").GetString());
        Assert.Contains("Dashboard version: 1.4.0", entry.GetProperty("exception").GetString());

        // A page failing in a loop is cut off after the per-minute limit.
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < ClientErrorEndpoints.PerMinute; i++)
            codes.Add((await viewer.PostAsJsonAsync("/api/client-errors", new { message = "again" })).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
    }

    [SkippableFact]
    public async Task System_status_reports_services_dependencies_and_the_host_disk()
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        await using var ctx = NewContext(allowRegistration: true);
        var superadmin = await RegisterOperatorAsync(ctx);

        // A worker's latest host reading: the disk is 95% full.
        var now = DateTime.UtcNow;
        await ctx.Collection<HostSampleDocument>(HostSamples.Collection).InsertOneAsync(new HostSampleDocument
            {
                Timestamp = now.AddSeconds(-10), CpuPercent = 12.5, CpuCount = 4, MemoryTotalBytes = 8L << 30,
                MemoryUsedBytes = 2L << 30, DiskTotalBytes = 100L << 30, DiskUsedBytes = 95L << 30, Load1 = 0.5,
                Load5 = 0.4, Load15 = 0.3, UptimeSeconds = 3600, ExpireAt = now.AddDays(1)
            });

        var status = await superadmin.GetFromJsonAsync<JsonElement>("/api/system/status");
        Assert.Equal("critical", status.GetProperty("status").GetString());
        Assert.Equal("ok", status.GetProperty("mongo").GetProperty("status").GetString());

        var host = status.GetProperty("host");
        Assert.Equal("critical", host.GetProperty("status").GetString());
        Assert.Equal(95, host.GetProperty("now").GetProperty("diskPercent").GetDouble());
        Assert.Single(host.GetProperty("history").EnumerateArray());

        var services = status.GetProperty("services").EnumerateArray()
            .ToDictionary(s => s.GetProperty("name").GetString()!, s => s.GetProperty("status").GetString());
        Assert.Equal(["ingest-api", "query-api", "worker-service", "dashboard"], services.Keys);
        // Only this process runs in the test: the others are unreachable.
        Assert.Equal("critical", services["ingest-api"]);
        var problems = status.GetProperty("problems").EnumerateArray()
            .Select(p => p.GetProperty("key").GetString()).ToList();
        Assert.Contains("host-disk", problems);
        Assert.Contains("service:ingest-api", problems);
        Assert.DoesNotContain("mongo", problems);

        // The worker's alert monitor reads the same on the internal port, without sign-in.
        var anonymous = ctx.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/status/system")).StatusCode);
        var internalRequest = new HttpRequestMessage(HttpMethod.Get, "/status/system");
        internalRequest.Headers.Host = $"localhost:{PlatformMetrics.DefaultPort}";
        var internalStatus = await anonymous.SendAsync(internalRequest);
        Assert.Equal(HttpStatusCode.OK, internalStatus.StatusCode);

        var viewer = ctx.Factory.CreateClient();
        (await viewer.PostAsJsonAsync("/api/auth/register", new AuthRequest("viewer@test.local", "test-password")))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/system/status")).StatusCode);
    }

    // ---- helpers ----

    private TestContext NewContext(bool allowRegistration = false)
    {
        var db = "test_" + Guid.NewGuid().ToString("N");
        return new TestContext(new QueryApiFactory(mongo.ConnectionString, db, allowRegistration),
            mongo.ConnectionString, db);
    }

    // Registers the known test app into the shared registry (replacing the old static Apps config),
    // then returns a client authenticated with a freshly issued operator session token.
    private static async Task<HttpClient> AuthedAsync(TestContext ctx)
    {
        await ctx.RegisterTestAppAsync();
        return await RegisterOperatorAsync(ctx);
    }

    // Creates an operator account via the public auth endpoint and returns its session token. Each test
    // runs against a fresh database, so registering the same email per test never collides.
    private static async Task<HttpClient> RegisterOperatorAsync(TestContext ctx)
    {
        var client = ctx.Factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/api/auth/register",
            new AuthRequest("operator@test.local", "test-password"));
        resp.EnsureSuccessStatusCode();
        return client; // signed in: the client keeps the session cookie
    }

    private static string Window()
    {
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(-30).ToString("o"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(30).ToString("o"));
        return $"?from={from}&to={to}";
    }

    private static HttpEventReadModel Http(string path, string method, int status, double durationMs,
        DateTimeOffset ts, string traceId)
    {
        return new HttpEventReadModel
        {
            Id = ObjectId.GenerateNewId(),
            AppId = AppId,
            Timestamp = ts,
            Path = path,
            Route = Metriquee.Shared.Contracts.Routes.NormalizePath(path),
            Method = method,
            StatusCode = status,
            DurationMs = durationMs,
            TraceId = traceId,
            Headers = new Dictionary<string, string?[]>()
        };
    }

    private sealed class TestContext(QueryApiFactory factory, string connectionString, string database)
        : IAsyncDisposable
    {
        public QueryApiFactory Factory { get; } = factory;
        private IMongoDatabase Db { get; } = new MongoClient(connectionString).GetDatabase(database);

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
        }

        public IMongoCollection<HttpEventReadModel> Http()
        {
            return Db.GetCollection<HttpEventReadModel>(MongoCollections.HttpEvents);
        }

        public IMongoCollection<T> Collection<T>(string name) => Db.GetCollection<T>(name);

        public IMongoCollection<BsonDocument> Raw(string collection)
        {
            return Db.GetCollection<BsonDocument>(collection);
        }

        public IMongoCollection<OperatorUserDocument> Users()
        {
            return Db.GetCollection<OperatorUserDocument>(OperatorUserStore.CollectionName);
        }

        public async Task<OperatorUserDocument?> UserAsync(string email)
        {
            return await Db.GetCollection<OperatorUserDocument>(OperatorUserStore.CollectionName)
                .Find(u => u.Email == email).FirstOrDefaultAsync();
        }

        public IMongoCollection<OperatorSessionDocument> Sessions()
        {
            return Db.GetCollection<OperatorSessionDocument>(OperatorSessionStore.CollectionName);
        }

        public IMongoCollection<HttpBodyReadModel> Bodies()
        {
            return Db.GetCollection<HttpBodyReadModel>(MongoCollections.HttpBodies);
        }

        public IMongoCollection<LogEventReadModel> Logs()
        {
            return Db.GetCollection<LogEventReadModel>(MongoCollections.LogEvents);
        }

        public IMongoCollection<ExceptionEventReadModel> Exceptions()
        {
            return Db.GetCollection<ExceptionEventReadModel>(MongoCollections.ExceptionEvents);
        }

        // Seeds the known test app into the shared app_registry and forces the host's cached
        // registry to load it, so {AppId} resolves on the very next request.
        public async Task RegisterTestAppAsync()
        {
            await Db.GetCollection<RegisteredAppDocument>("app_registry").ReplaceOneAsync(
                Builders<RegisteredAppDocument>.Filter.Eq("_id", AppId),
                new RegisteredAppDocument
                {
                    AppId = AppId,
                    Name = "Test App",
                    Env = "test",
                    CreatedAt = DateTime.UtcNow,
                    Keys =
                    [
                        new IngestKeyDocument
                        {
                            KeyId = "test-key-id",
                            Hash = IngestKeys.Hash(QueryApiFactory.IngestKey),
                            Prefix = IngestKeys.Prefix(QueryApiFactory.IngestKey),
                            CreatedAt = DateTime.UtcNow
                        }
                    ]
                },
                new ReplaceOptions { IsUpsert = true });

            await Factory.Services.GetRequiredService<RegisteredAppStore>().RefreshAsync(CancellationToken.None);
        }
    }
}