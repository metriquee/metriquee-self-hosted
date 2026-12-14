using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Metriquee.IngestApi.Auth;

/// <summary>
///     Per-key request limit for ingest: each ingest key may send <c>Ingest:RateLimitPerSecond</c> requests a
///     second (default 100; <c>INGEST_RATE_LIMIT_PER_SECOND</c> in <c>.env</c>). Above that the API answers
///     429 with <c>Retry-After</c>, and the SDK backs off. <see cref="IngestKeyMiddleware" /> runs first and
///     has already rejected requests without a valid key, so the limiter partitions by the key it resolved.
/// </summary>
public static class IngestRateLimiting
{
    public const string PolicyName = "ingest-key";
    public const int DefaultPerSecond = 100;

    public sealed class Settings
    {
        public int RateLimitPerSecond { get; init; } = DefaultPerSecond;
    }

    public static IServiceCollection AddIngestRateLimiting(this IServiceCollection services, IConfiguration config)
    {
        // Read when the first request needs it, not here: configuration added after registration counts too.
        services.Configure<Settings>(config.GetSection("Ingest"));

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
                if (!IngestKeyMiddleware.TryGetKey(http, out var key))
                    return RateLimitPartition.GetNoLimiter("no-key");

                var perSecond = Math.Max(1,
                    http.RequestServices.GetRequiredService<IOptions<Settings>>().Value.RateLimitPerSecond);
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
