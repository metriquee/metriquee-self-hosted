using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>Small guards shared by the query handlers for app resolution, range and limit parsing.</summary>
internal static class EndpointHelpers
{
    public static bool TryApp(AppRegistry registry, string appId, out RegisteredApp app, out IResult error)
    {
        if (registry.TryResolve(appId, out app))
        {
            error = null!;
            return true;
        }

        error = ApiResults.NotFound($"Unknown appId '{appId}'.");
        return false;
    }

    public static bool TryRange(string? from, string? to, QueryLimitsSettings limits, out TimeRange range,
        out IResult error)
    {
        if (TimeRange.TryParse(from, to, limits.MaxRangeDays, out range, out var message))
        {
            error = null!;
            return true;
        }

        error = ApiResults.BadRequest(message!);
        return false;
    }

    public static int ResolveLimit(int? limit, QueryLimitsSettings limits)
    {
        return Math.Clamp(limit ?? limits.DefaultPageSize, 1, limits.MaxPageSize);
    }
}