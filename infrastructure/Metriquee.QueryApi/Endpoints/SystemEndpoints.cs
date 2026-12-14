using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Reads;
using Metriquee.Shared.Contracts;
using Microsoft.Extensions.Options;
using static Metriquee.QueryApi.Endpoints.EndpointHelpers;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>The platform itself, for superadmins: its services' logs.</summary>
internal static class SystemEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var group = api.MapGroup("/system").RequireRole(OperatorRoles.SuperAdmin);

        group.MapGet("/logs", async Task<IResult> (
            string? from, string? to, string? service, string? minLevel, string? q, string? cursor, int? limit,
            SystemLogReads logs, IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;
            if (!string.IsNullOrEmpty(service) && !SystemLogReads.Services.Contains(service))
                return ApiResults.BadRequest($"Unknown service '{service}'.");

            string? level = null;
            if (!string.IsNullOrWhiteSpace(minLevel) && (level = LogLevels.Normalize(minLevel)) is null)
                return ApiResults.BadRequest($"Unknown level '{minLevel}'.");

            Cursor? keyset = Cursor.TryDecode(cursor, out var c) ? c : null;
            return Results.Ok(await logs.ListAsync(range, service, level, q, keyset,
                ResolveLimit(limit, limits.Value), ct));
        });
    }
}
