namespace Metriquee.QueryApi.Configuration;

/// <summary>
///     The public ingest URL — where instrumented apps send telemetry. It is embedded in the connection
///     string handed to apps on registration (<c>scheme://&lt;apiKey&gt;@host:port/ingest</c>).
///     <para>
///         Leave <see cref="BaseUrl" /> empty (the default) and it is <c>&lt;the address the operator opened the
///         dashboard on&gt;/ingest</c>: the same single port serves the dashboard, the Query API and ingest. An
///         operator on http://192.168.1.50:8380 hands out http://192.168.1.50:8380/ingest rather than a
///         localhost that only resolves on the server itself.
///     </para>
///     <para>
///         Set it explicitly (env: <c>Ingest__BaseUrl</c>) when apps must reach ingest at another address than
///         operators reach the dashboard; an explicit value always wins.
///     </para>
/// </summary>
public sealed class IngestSettings
{
    public const string SectionName = "Ingest";

    /// <summary>Path of the ingest API behind the single entry point.</summary>
    public const string PathPrefix = "/ingest";

    /// <summary>Explicit public URL. Empty means "derive it from the request".</summary>
    public string BaseUrl { get; init; } = "";
}
