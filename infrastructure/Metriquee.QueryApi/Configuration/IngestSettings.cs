namespace Metriquee.QueryApi.Configuration;

/// <summary>
///     The ingest API's public URL — where instrumented apps send telemetry. It is embedded in the
///     connection string handed to apps on registration (<c>scheme://&lt;apiKey&gt;@host</c>).
///     <para>
///         Leave <see cref="BaseUrl" /> empty (the default) and it is derived per-request from the
///         host the operator reached the dashboard on, combined with <see cref="Port" />. That way an
///         operator on http://192.168.1.50:3000 gets http://192.168.1.50:5000 rather than a localhost
///         that only resolves on the server itself.
///     </para>
///     <para>
///         Set it explicitly (env: <c>Ingest__BaseUrl</c>) when the ingest API sits behind your own
///         proxy/TLS or on a different hostname — an explicit value always wins.
///     </para>
/// </summary>
public sealed class IngestSettings
{
    public const string SectionName = "Ingest";

    /// <summary>Explicit public URL. Empty means "derive it from the request".</summary>
    public string BaseUrl { get; init; } = "";

    /// <summary>Published port of the ingest API, used only when <see cref="BaseUrl" /> is empty.</summary>
    public int Port { get; init; } = 5000;
}
