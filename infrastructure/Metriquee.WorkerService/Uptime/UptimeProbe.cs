using System.Diagnostics;
using System.Net.Security;
using System.Text;
using Metriquee.Shared.Uptime;

namespace Metriquee.WorkerService.Uptime;

/// <summary>What one request to a check's URL returned. <see cref="Error" /> is set when it did not complete.</summary>
public sealed record ProbeResponse(int? StatusCode, string? Body, double LatencyMs, DateTime? CertExpiresAt, string? Error);

/// <summary>Sends a check's request. Replaced in tests.</summary>
public interface IUptimeHttp
{
    Task<ProbeResponse> SendAsync(UptimeCheckDocument check, CancellationToken ct);
}

/// <summary>
///     Requests the URL from this server with a fresh connection each time (so the TLS certificate is seen on every
///     run), following up to 5 redirects. The body is read up to 1 MB for the keyword.
/// </summary>
public sealed class UptimeHttp : IUptimeHttp
{
    private const int MaxBodyBytes = 1024 * 1024;

    public async Task<ProbeResponse> SendAsync(UptimeCheckDocument check, CancellationToken ct)
    {
        DateTime? certExpiry = null;
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            ConnectTimeout = TimeSpan.FromSeconds(check.TimeoutSeconds),
            PooledConnectionLifetime = TimeSpan.Zero,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, cert, _, errors) =>
                {
                    if (cert is System.Security.Cryptography.X509Certificates.X509Certificate2 c)
                        certExpiry = c.NotAfter.ToUniversalTime();
                    return errors == SslPolicyErrors.None;
                }
            }
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(check.TimeoutSeconds) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Metriquee-Uptime/1.0");

        var watch = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(check.Method), check.Url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            string? body = null;
            if (check.Keyword is not null && check.Method != "HEAD")
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                var buffer = new byte[MaxBodyBytes];
                var read = 0;
                int n;
                while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), ct)) > 0) read += n;
                body = Encoding.UTF8.GetString(buffer, 0, read);
            }

            return new ProbeResponse((int)response.StatusCode, body, watch.Elapsed.TotalMilliseconds, certExpiry, null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ProbeResponse(null, null, watch.Elapsed.TotalMilliseconds, certExpiry,
                $"No response within {check.TimeoutSeconds} s");
        }
        catch (HttpRequestException ex)
        {
            var reason = ex.InnerException is System.Security.Authentication.AuthenticationException
                ? "TLS certificate is not valid"
                : ex.GetBaseException().Message;
            return new ProbeResponse(null, null, watch.Elapsed.TotalMilliseconds, certExpiry, reason);
        }
    }
}

/// <summary>Judges a response against a check's expectations.</summary>
public static class UptimeJudge
{
    /// <summary>Null when the run passed, else why it failed.</summary>
    public static string? Failure(UptimeCheckDocument check, ProbeResponse response)
    {
        if (response.Error is not null) return response.Error;
        if (response.StatusCode is not { } code || code < check.ExpectedStatusMin || code > check.ExpectedStatusMax)
            return $"Status {response.StatusCode} (expected {check.ExpectedStatusMin}–{check.ExpectedStatusMax})";
        if (check.Keyword is { Length: > 0 } keyword && check.Method != "HEAD"
                                                     && response.Body?.Contains(keyword, StringComparison.Ordinal) != true)
            return $"Keyword \"{keyword}\" not found";
        if (check.MaxLatencyMs is { } max && response.LatencyMs > max)
            return $"Slow: {response.LatencyMs:0} ms (limit {max} ms)";
        return null;
    }
}
