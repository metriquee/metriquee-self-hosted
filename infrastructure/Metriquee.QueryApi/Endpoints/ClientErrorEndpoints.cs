using System.Threading.RateLimiting;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.Shared.Logging;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>An error the dashboard caught in the browser (a page or chart that failed to draw).</summary>
public sealed record ClientErrorReport(
    string? Message,
    string? Name,
    string? Stack,
    string? ComponentStack,
    string? Path,
    string? Release);

/// <summary>
///     Dashboard errors go to System logs (service <c>dashboard</c>, level Error), with the operator who saw
///     them as the instance and the page as the category. At most <see cref="PerMinute" /> reports per
///     operator per minute, so a page that fails in a loop cannot flood the log.
/// </summary>
public static class ClientErrorEndpoints
{
    public const int PerMinute = 20;
    public const int MaxMessage = 1_000;
    public const int MaxDetail = 16_000;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/client-errors", (ClientErrorReport? report, HttpContext http, SystemLogQueue queue,
            ClientErrorThrottle throttle) =>
        {
            if (report is null || string.IsNullOrWhiteSpace(report.Message))
                return ApiResults.BadRequest("Field 'message' is required.");

            var op = http.RequireOperator();
            if (!throttle.TryTake(op.Email))
                return Results.Problem("Too many error reports. They are dropped for a minute.",
                    statusCode: StatusCodes.Status429TooManyRequests, title: "Too Many Requests");

            queue.Write(ToLogEntry(report, op.Email, DateTime.UtcNow));
            return Results.Accepted();
        });
    }

    internal static SystemLogDocument ToLogEntry(ClientErrorReport report, string operatorEmail, DateTime now)
    {
        var name = Clip(report.Name, 200);
        var message = Clip(report.Message, MaxMessage)!;
        var detail = string.Join("\n\n", new[]
        {
            $"{name ?? "Error"}: {message}",
            Clip(report.Stack, MaxDetail),
            report.ComponentStack is { Length: > 0 } cs ? "Component stack:" + Clip(cs, MaxDetail) : null,
            report.Release is { Length: > 0 } r ? "Dashboard version: " + Clip(r, 100) : null
        }.Where(part => !string.IsNullOrWhiteSpace(part)));

        return new SystemLogDocument
        {
            Timestamp = now,
            Service = SystemLogs.Dashboard,
            Instance = operatorEmail,
            Level = "Error",
            Category = Clip(report.Path, 300) ?? "/",
            Message = message,
            ExceptionType = name,
            Exception = detail,
            ExpireAt = now.AddDays(SystemLogs.Days)
        };
    }

    private static string? Clip(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        return v.Length <= max ? v : v[..max] + "…";
    }
}

/// <summary>Per-operator limit on dashboard error reports (in memory, per replica).</summary>
public sealed class ClientErrorThrottle : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = ClientErrorEndpoints.PerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));

    public bool TryTake(string operatorEmail)
    {
        using var lease = _limiter.AttemptAcquire(operatorEmail);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
