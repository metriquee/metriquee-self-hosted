using System.Globalization;

namespace Metriquee.QueryApi.Common;

public readonly record struct TimeRange(DateTimeOffset From, DateTimeOffset To)
{
    public double TotalSeconds => Math.Max(1, (To - From).TotalSeconds);

    /// <summary>
    ///     Parses <c>from</c>/<c>to</c> ISO-8601 query params. Defaults: <c>to = now</c>,
    ///     <c>from = to - 1h</c>. Returns false (with a reason) on malformed input, an inverted
    ///     range, or a span exceeding <paramref name="maxRangeDays" />.
    /// </summary>
    public static bool TryParse(string? from, string? to, int maxRangeDays, out TimeRange range, out string? error)
    {
        range = default;
        error = null;

        var now = DateTimeOffset.UtcNow;

        DateTimeOffset toValue;
        if (string.IsNullOrEmpty(to))
        {
            toValue = now;
        }
        else if (!TryParseInstant(to, out toValue))
        {
            error = "Invalid 'to' timestamp; expected ISO-8601.";
            return false;
        }

        DateTimeOffset fromValue;
        if (string.IsNullOrEmpty(from))
        {
            fromValue = toValue.AddHours(-1);
        }
        else if (!TryParseInstant(from, out fromValue))
        {
            error = "Invalid 'from' timestamp; expected ISO-8601.";
            return false;
        }

        if (fromValue >= toValue)
        {
            error = "'from' must be earlier than 'to'.";
            return false;
        }

        if ((toValue - fromValue).TotalDays > maxRangeDays)
        {
            error = $"Time range exceeds the maximum of {maxRangeDays} days.";
            return false;
        }

        range = new TimeRange(fromValue.ToUniversalTime(), toValue.ToUniversalTime());
        return true;
    }

    private static bool TryParseInstant(string value, out DateTimeOffset result)
    {
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out result);
    }
}