namespace Metriquee.QueryApi.Common;

/// <summary>
///     Parses the <c>status</c> query param, which accepts either an exact code ("503") or a
///     class ("5xx", "2xx"). Produces an inclusive [min, max] range to match against StatusCode.
/// </summary>
public readonly record struct StatusFilter(int Min, int Max)
{
    public static bool TryParse(string? value, out StatusFilter filter, out string? error)
    {
        filter = default;
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "empty";
            return false;
        }

        value = value.Trim().ToLowerInvariant();

        if (value.Length == 3 && value[0] is >= '1' and <= '5' && value.EndsWith("xx"))
        {
            var hundreds = (value[0] - '0') * 100;
            filter = new StatusFilter(hundreds, hundreds + 99);
            return true;
        }

        if (int.TryParse(value, out var code) && code is >= 100 and <= 599)
        {
            filter = new StatusFilter(code, code);
            return true;
        }

        error = "Invalid 'status'; use an exact code (e.g. 503) or a class (e.g. 5xx).";
        return false;
    }
}