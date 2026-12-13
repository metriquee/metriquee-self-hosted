using System.Globalization;
using System.Threading.RateLimiting;
using Metriquee.Shared.Apps;
using Microsoft.AspNetCore.RateLimiting;

namespace Metriquee.IngestApi.Auth;

/// <summary>
///     Per-key request limit for ingest: each ingest key may send <c>Ingest:RateLimitPerSecond</c> requests a
///     second (default 100; <c>INGEST_RATE_LIMIT_PER_SECOND</c> in <c>.env</c>). Above that the API answers
///     429 with <c>Retry-After</c>, and the SDK backs off. Requests without a valid key are not limited here:
///     they are rejected with 401 anyway.
/// </summary>
public static class IngestRateLimiting
{
    public const string PolicyName = "ingest-key";
    public const int DefaultPerSecond = 100;

    public static IServiceCollection AddIngestRateLimiting(this IServiceCollection services, IConfiguration config)
    {
        var perSecond = Math.Max(1, config.GetValue("Ingest:RateLimitPerSecond", DefaultPerSecond));

        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                    ? Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))
                    : 1;
                context.HttpContext.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };

            options.AddPolicy(PolicyName, http =>
            {
                var registry = http.RequestServices.GetRequiredService<RegisteredAppStore>();
                if (!http.Request.Headers.TryGetValue("X-Api-Key", out var raw)
                    || !registry.TryResolveKey(raw.ToString(), out var key))
                    return RateLimitPartition.GetNoLimiter("no-key");

                return RateLimitPartition.GetTokenBucketLimiter(key.KeyId, _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = perSecond,
                    TokensPerPeriod = perSecond,
                    ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
        });
    }
}
