namespace Metriquee.Shared.Alerting;

public static class AlertingDefaults
{
    /// <summary>Named <see cref="System.Net.Http.IHttpClientFactory" /> client used by all providers.</summary>
    public const string HttpClientName = "metriquee-alerts";

    /// <summary>Per-request delivery timeout for outbound provider calls.</summary>
    public static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(10);
}
