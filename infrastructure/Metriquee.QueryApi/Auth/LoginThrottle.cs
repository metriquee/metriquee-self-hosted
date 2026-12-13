using System.Threading.RateLimiting;

namespace Metriquee.QueryApi.Auth;

/// <summary>
///     Brute-force protection for sign-in. At most <see cref="AttemptsPerMinute" /> attempts per minute per
///     client IP and email (kept in memory, per replica), and after <see cref="MaxFailures" /> wrong passwords
///     in a row the account itself is locked for <see cref="LockDuration" /> (kept on the account, so it holds
///     across replicas and restarts).
/// </summary>
public sealed class LoginThrottle : IDisposable
{
    public const int AttemptsPerMinute = 5;
    public const int MaxFailures = 10;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = AttemptsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));

    /// <summary>Takes one attempt for this IP and email. Null when allowed, else how long to wait.</summary>
    public TimeSpan? TryAttempt(HttpContext http, string email)
    {
        var key = $"{http.Connection.RemoteIpAddress}|{email}";
        using var lease = _limiter.AttemptAcquire(key);
        if (lease.IsAcquired) return null;
        return lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : TimeSpan.FromMinutes(1);
    }

    public void Dispose() => _limiter.Dispose();
}
