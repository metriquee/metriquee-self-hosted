using System.Net;
using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Reads;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Exceptions;
using Metriquee.Shared.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using Xunit;

namespace Metriquee.QueryApi.Tests;

public class UnitTests
{
    [Fact]
    public void Fingerprint_uses_app_frames_without_lines_and_ignores_the_message()
    {
        const string a = "   at Shop.OrderService.<Load>b__4_0(Int32 id) in /a.cs:line 3\n   at Shop.Api.Get() in /b.cs:line 9\n   at System.Threading.Tasks.Task.Run()";
        const string b = "   at Shop.OrderService.<Load>b__7_1(Int32 id) in /a.cs:line 30\n   at Shop.Api.Get() in /b.cs:line 90";
        Assert.Equal(ExceptionFingerprint.Compute("E", "Order 1", a), ExceptionFingerprint.Compute("E", "Order 2", b));
        Assert.NotEqual(ExceptionFingerprint.Compute("E", "x", a), ExceptionFingerprint.Compute("F", "x", a));
        Assert.Equal(["Shop.OrderService.<Load>b__", "Shop.Api.Get", "System.Threading.Tasks.Task.Run"],
            ExceptionFingerprint.Frames(a));

        // Only framework frames: those are used. No stack: the normalized message decides.
        Assert.Contains("System.Threading.Tasks.Task.Run", ExceptionFingerprint.Compute("E", "x", "   at System.Threading.Tasks.Task.Run()"));
        Assert.Equal(ExceptionFingerprint.Compute("E", "User 'bob' 42 not found", null),
            ExceptionFingerprint.Compute("E", "User 'alice' 7 not found", ""));
        Assert.Equal("Key {…} at {…} ({…})",
            ExceptionFingerprint.NormalizeMessage("Key \"a\" at 0x1F (5d1c2a6e-0b8a-4c55-9a51-3f1f3c0a9e10)"));
        Assert.True(IssueKey.IsWellFormed(IssueKey.Compute("app", "E", "m", null)));
        Assert.False(IssueKey.IsWellFormed("not-a-key"));
    }

    private static string Js(string message, params string[] frames) =>
        ExceptionFingerprint.Compute("Error", message, string.Join('\n', frames.Select(f => "    at " + f)), "javascript");

    [Fact]
    public void Fingerprint_of_a_JavaScript_stack_uses_the_apps_named_functions()
    {
        // Another server, release folder, line and async marker; packages and Node.js between: one issue.
        var a = Js("Order 1 not found", "OrderService.load (/srv/app/src/orders.js:10:5)",
            "async handler (/srv/app/src/routes/orders.js:22:9)", "Layer.handle (/srv/app/node_modules/router/lib/layer.js:152:17)");
        Assert.Equal("Error\nOrderService.load src/orders.js\nhandler routes/orders.js", a);
        Assert.Equal(a, Js("Order 2 not found", @"OrderService.load (D:\work\src\orders.js:14:1)",
            "processTicksAndRejections (node:internal/process/task_queues:104:5)",
            "Object.handler [as get] (file:///D:/work/src/routes/orders.js:30:2)"));
        Assert.NotEqual(a, Js("Order 1 not found", "OrderService.load (/srv/app/src/users.js:10:5)"));

        // Build hashes in bundle names do not count.
        Assert.Equal(Js("x", "GET (/app/.next/server/chunks/page-3fa8bc91.js:1:200)"),
            Js("x", "GET (/app/.next/server/chunks/page-77e0d1a2.js:1:900)"));
    }

    [Fact]
    public void Fingerprint_of_a_JavaScript_stack_without_a_named_app_function_uses_the_message_too()
    {
        // Two inline handlers of one file: told apart by the message, not by the line.
        var a = Js("Order 1 not found", "/app/src/app.js:10:5", "Array.map (<anonymous>)");
        Assert.Equal("Error\n<anonymous> src/app.js\nmessage:Order {…} not found", a);
        Assert.Equal(a, Js("Order 2 not found", "Object.<anonymous> (/app/src/app.js:99:5)"));
        Assert.NotEqual(a, Js("Payment refused", "/app/src/app.js:20:5"));

        // Only Node.js frames: those are used. No stack: the message decides.
        var refused = Js("connect ECONNREFUSED 10.0.0.1:5432", "TCPConnectWrap.afterConnect [as oncomplete] (node:net:1611:16)");
        Assert.Equal("Error\nTCPConnectWrap.afterConnect node:net\nmessage:connect ECONNREFUSED {…}", refused);
        Assert.Equal("Error\nmessage:Order {…}", ExceptionFingerprint.Compute("Error", "Order 5", "", "javascript"));

        // Any other language, or none, keeps the .NET rule.
        const string dotnet = "   at Shop.Api.Get() in /b.cs:line 9";
        Assert.Equal(ExceptionFingerprint.Compute("E", "x", dotnet), ExceptionFingerprint.Compute("E", "x", dotnet, "csharp"));
    }

    [Fact]
    public void Latency_histogram_percentiles_stay_within_eight_percent()
    {
        foreach (var ms in new[] { 0.3, 1.0, 7.5, 42.0, 380.0, 12_000.0 })
        {
            var value = Metriquee.Shared.Rollups.LatencyHistogram.Value(Metriquee.Shared.Rollups.LatencyHistogram.Index(ms));
            Assert.InRange(value, ms * 0.92, ms * 1.08);
        }

        Assert.Equal(0, Metriquee.Shared.Rollups.LatencyHistogram.Index(0.04));
        Assert.Null(Metriquee.Shared.Rollups.LatencyHistogram.Percentile(new Dictionary<int, long>(), 0.5));
    }

    [Fact]
    public void Cursor_round_trips()
    {
        var id = ObjectId.GenerateNewId();
        var ts = new DateTimeOffset(2026, 6, 20, 10, 30, 0, TimeSpan.Zero);
        var encoded = new Cursor(ts, id).Encode();

        Assert.True(Cursor.TryDecode(encoded, out var decoded));
        Assert.Equal(ts, decoded.Timestamp);
        Assert.Equal(id, decoded.Id);
    }

    [Fact]
    public void Cursor_decode_rejects_garbage()
    {
        Assert.False(Cursor.TryDecode("not-a-cursor!!", out _));
        Assert.False(Cursor.TryDecode(null, out _));
    }

    [Theory]
    [InlineData("5xx", 500, 599)]
    [InlineData("2xx", 200, 299)]
    [InlineData("503", 503, 503)]
    public void StatusFilter_parses_codes_and_classes(string input, int min, int max)
    {
        Assert.True(StatusFilter.TryParse(input, out var f, out _));
        Assert.Equal(min, f.Min);
        Assert.Equal(max, f.Max);
    }

    [Theory]
    [InlineData("6xx")]
    [InlineData("abc")]
    [InlineData("99")]
    public void StatusFilter_rejects_invalid(string input)
    {
        Assert.False(StatusFilter.TryParse(input, out _, out _));
    }

    [Fact]
    public void Connection_string_template_has_the_key_placeholder_where_the_key_goes()
    {
        Assert.Equal("http://<api-key>@192.168.1.50:8380/ingest",
            ConnectionStrings.Template("http://192.168.1.50:8380/ingest/"));
        Assert.Equal("https://mq_live_a%2Bb@metriquee.example.com/ingest",
            ConnectionStrings.Build("https://metriquee.example.com/ingest", "mq_live_a+b"));
    }

    [Fact]
    public void Ingest_key_is_stored_as_hash_and_prefix_only()
    {
        var key = IngestKeys.Generate("prod");

        Assert.StartsWith("mq_live_", key);
        Assert.Equal(IngestKeys.Hash(key), IngestKeys.Hash(key));
        Assert.Equal(64, IngestKeys.Hash(key).Length);
        Assert.DoesNotContain(key, IngestKeys.Hash(key));
        Assert.Equal(key[..IngestKeys.PrefixLength], IngestKeys.Prefix(key));
        Assert.StartsWith("mq_test_", IngestKeys.Generate("staging"));
    }

    [Fact]
    public void New_app_ids_are_unique_guids()
    {
        var a = AppId.New();
        Assert.NotEqual(a, AppId.New());
        Assert.True(Guid.TryParseExact(a, "N", out _));
    }

    [Fact]
    public void Step_parses_explicit_and_rejects_bad_unit()
    {
        var range = new TimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow);

        Assert.True(StepSpec.TryParse("5m", range, out var step, out _));
        Assert.Equal("minute", step.Unit);
        Assert.Equal(5, step.BinSize);

        Assert.False(StepSpec.TryParse("5y", range, out _, out _));
    }

    [Fact]
    public void OffsetCursor_round_trips()
    {
        Assert.Equal(50, OffsetCursor.Decode(OffsetCursor.Encode(50)));
        Assert.Equal(0, OffsetCursor.Decode(null));
    }

    // Regression state machine (M5): a *resolved* issue flips to *regressed* when the prior fix no longer
    // covers the recurrence. The caller has already established the prior status was "resolved".
    private static readonly DateTime Fixed = new(2026, 6, 20, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Regression_when_resolved_without_a_release()
    {
        // No release recorded at resolution → any recurrence regresses.
        Assert.True(IssueRegression.ShouldRegress(null, Fixed, "v2", Fixed.AddMinutes(-5)));
    }

    [Fact]
    public void Regression_when_recurs_in_a_different_release()
    {
        Assert.True(IssueRegression.ShouldRegress("v1", Fixed, "v2", Fixed.AddMinutes(1)));
    }

    [Fact]
    public void Regression_when_recurs_after_the_fix_in_the_same_release()
    {
        Assert.True(IssueRegression.ShouldRegress("v1", Fixed, "v1", Fixed.AddMinutes(1)));
    }

    [Fact]
    public void No_regression_for_a_stale_event_in_the_release_it_was_fixed_in()
    {
        // Same release as the fix, and the occurrence predates the fix → it's an old event, not a regression.
        Assert.False(IssueRegression.ShouldRegress("v1", Fixed, "v1", Fixed.AddMinutes(-1)));
    }

    // ---- IngestBaseUrlResolver -------------------------------------------
    // The URL these produce is embedded in the connection string an app pastes
    // into its config, so "localhost" leaking out is a broken install for anyone
    // running the app on a different machine.

    private static IngestBaseUrlResolver Resolver(string configuredBaseUrl, HttpContext? context = null)
    {
        var settings = new IngestSettings { BaseUrl = configuredBaseUrl };
        var accessor = new HttpContextAccessor { HttpContext = context };
        return new IngestBaseUrlResolver(Options.Create(settings), accessor);
    }

    private static HttpContext Request(string host, string scheme = "http", params string[] headers)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = scheme;
        ctx.Request.Host = new HostString(host);
        for (var i = 0; i + 1 < headers.Length; i += 2) ctx.Request.Headers[headers[i]] = headers[i + 1];
        return ctx;
    }

    [Fact]
    public void Ingest_url_prefers_an_explicit_setting()
    {
        var resolver = Resolver("https://ingest.example.com/", context: Request("192.168.1.50"));
        Assert.Equal("https://ingest.example.com", resolver.Resolve());
    }

    [Fact]
    public void Ingest_url_follows_the_host_the_operator_used()
    {
        var resolver = Resolver("", context: Request("192.168.1.50:8380"));
        Assert.Equal("http://192.168.1.50:8380/ingest", resolver.Resolve());
    }

    [Fact]
    public void Ingest_url_ignores_forwarded_headers_the_middleware_did_not_apply()
    {
        // Raw headers from an untrusted sender stay on the request but must not steer the URL.
        var ctx = Request("query-api", "http", "X-Forwarded-Host", "evil.example", "X-Forwarded-Proto", "https");
        Assert.Equal("http://query-api/ingest", Resolver("", context: ctx).Resolve());
    }

    [Theory]
    [InlineData("172.30.0.5", "https://metriquee.example.com:8380/ingest")] // the bundled nginx (trusted)
    [InlineData("203.0.113.9", "http://query-api/ingest")] // anyone else: headers ignored
    public async Task Forwarded_headers_apply_only_from_trusted_proxies(string remoteIp, string expected)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TrustedProxies"] = "172.30.0.0/16" })
            .Build();
        var options = new ServiceCollection().AddTrustedForwardedHeaders(config).BuildServiceProvider()
            .GetRequiredService<IOptions<ForwardedHeadersOptions>>();
        var ctx = Request("query-api", "http", "X-Forwarded-Host", "metriquee.example.com:8380",
            "X-Forwarded-Proto", "https", "X-Forwarded-For", "198.51.100.7");
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);

        await new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, options).Invoke(ctx);

        Assert.Equal(expected, Resolver("", context: ctx).Resolve());
    }

    [Fact]
    public void Trusted_proxies_accept_ips_and_cidrs_and_reject_junk()
    {
        var list = TrustedProxies.Build("10.1.2.3, 192.168.10.0/24", []);
        Assert.Contains(list, n => n.Contains(IPAddress.Parse("10.1.2.3")));
        Assert.Contains(list, n => n.Contains(IPAddress.Parse("192.168.10.77")));
        Assert.Contains(list, n => n.Contains(IPAddress.Loopback));
        Assert.DoesNotContain(list, n => n.Contains(IPAddress.Parse("192.168.11.1")));
        Assert.Throws<FormatException>(() => TrustedProxies.Build("not-an-ip", []));
    }

    [Fact]
    public void Ingest_url_keeps_ipv6_literals_bracketed()
    {
        var resolver = Resolver("", context: Request("[fe80::1]:8380"));
        Assert.Equal("http://[fe80::1]:8380/ingest", resolver.Resolve());
    }

    [Fact]
    public void Ingest_url_keeps_the_port_the_operator_used()
    {
        var resolver = Resolver("", Request("10.0.0.9:9443", "https"));
        Assert.Equal("https://10.0.0.9:9443/ingest", resolver.Resolve());
    }

    [Fact]
    public void Ingest_url_falls_back_when_there_is_no_request()
    {
        // e.g. resolved from a background scope rather than an operator request.
        Assert.Equal("http://localhost:8380/ingest", Resolver("").Resolve());
    }
}