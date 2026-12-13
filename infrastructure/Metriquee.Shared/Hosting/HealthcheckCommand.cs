namespace Metriquee.Shared.Hosting;

/// <summary>
///     The container healthcheck. The service images are chiseled (no shell, no curl), so Docker runs the
///     service's own binary with <c>--healthcheck</c>: it calls the running instance's health endpoint on
///     localhost and exits 0 when it answers 2xx, 1 otherwise. The host is never built in this mode.
///     <code>healthcheck: { test: ["CMD", "dotnet", "Metriquee.IngestApi.dll", "--healthcheck"] }</code>
/// </summary>
public static class HealthcheckCommand
{
    public const string Flag = "--healthcheck";

    /// <summary>
    ///     Runs the healthcheck when <paramref name="args" /> asks for it and returns its exit code; returns
    ///     null otherwise, and the caller starts the service as usual.
    /// </summary>
    public static int? TryRun(string[] args, string path, int port = 8080)
    {
        if (!args.Contains(Flag, StringComparer.Ordinal)) return null;

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            using var response = http.GetAsync($"http://127.0.0.1:{port}{path}").GetAwaiter().GetResult();
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch
        {
            return 1;
        }
    }
}
