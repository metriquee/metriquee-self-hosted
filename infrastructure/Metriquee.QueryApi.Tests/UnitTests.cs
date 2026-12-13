using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Reads;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using Xunit;

namespace Metriquee.QueryApi.Tests;

public class UnitTests
{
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

    private static IngestBaseUrlResolver Resolver(
        string configuredBaseUrl, int port = 5000, HttpContext? context = null)
    {
        var settings = new IngestSettings { BaseUrl = configuredBaseUrl, Port = port };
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
        var resolver = Resolver("", context: Request("192.168.1.50:3000"));
        Assert.Equal("http://192.168.1.50:5000", resolver.Resolve());
    }

    [Fact]
    public void Ingest_url_uses_forwarded_headers_from_the_dashboard_proxy()
    {
        // The dashboard's nginx sets these; Host would otherwise be the internal name.
        var ctx = Request("query-api", "http", "X-Forwarded-Host", "metriquee.example.com", "X-Forwarded-Proto", "https");
        Assert.Equal("https://metriquee.example.com:5000", Resolver("", context: ctx).Resolve());
    }

    [Fact]
    public void Ingest_url_takes_the_client_facing_value_from_a_chained_proxy()
    {
        var ctx = Request("query-api", "http", "X-Forwarded-Host", "edge.example.com, inner.local");
        Assert.Equal("http://edge.example.com:5000", Resolver("", context: ctx).Resolve());
    }

    [Fact]
    public void Ingest_url_keeps_ipv6_literals_bracketed()
    {
        var resolver = Resolver("", context: Request("[fe80::1]:3000"));
        Assert.Equal("http://[fe80::1]:5000", resolver.Resolve());
    }

    [Fact]
    public void Ingest_url_honours_a_custom_ingest_port()
    {
        var resolver = Resolver("", 15000, Request("10.0.0.9:3000"));
        Assert.Equal("http://10.0.0.9:15000", resolver.Resolve());
    }

    [Fact]
    public void Ingest_url_falls_back_when_there_is_no_request()
    {
        // e.g. resolved from a background scope rather than an operator request.
        Assert.Equal("http://localhost:5000", Resolver("").Resolve());
    }
}