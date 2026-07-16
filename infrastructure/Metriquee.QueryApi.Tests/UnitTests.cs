using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Reads;
using Metriquee.Shared.Exceptions;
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
    public void AppId_is_deterministic_and_not_the_raw_key()
    {
        var a = AppRegistry.ComputeAppId("dev-api-key-change-me");
        var b = AppRegistry.ComputeAppId("dev-api-key-change-me");

        Assert.Equal(a, b);
        Assert.Equal(16, a.Length);
        Assert.DoesNotContain("dev-api-key", a);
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
}