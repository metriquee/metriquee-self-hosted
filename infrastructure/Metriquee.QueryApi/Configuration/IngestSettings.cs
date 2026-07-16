namespace Metriquee.QueryApi.Configuration;

/// <summary>
///     The collector's public ingest URL — where instrumented apps send telemetry. It is embedded in the
///     connection string handed to apps on registration (<c>scheme://&lt;apiKey&gt;@host</c>), so set it to
///     the externally reachable collector endpoint for a real deployment (env: <c>Ingest__BaseUrl</c>).
/// </summary>
public sealed class IngestSettings
{
    public const string SectionName = "Ingest";

    public string BaseUrl { get; init; } = "http://localhost:8080";
}