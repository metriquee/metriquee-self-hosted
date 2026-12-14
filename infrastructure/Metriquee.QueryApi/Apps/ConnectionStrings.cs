namespace Metriquee.QueryApi.Apps;

public static class ConnectionStrings
{
    // Combines the ingest API URL and the ingest key into one connection string:
    // scheme://<apiKey>@host[:port][/path]. The agent splits it back into BaseUrl + ApiKey.
    public static string Build(string ingestBaseUrl, string apiKey) =>
        Compose(ingestBaseUrl, Uri.EscapeDataString(apiKey));

    /// <summary>Where the key goes in <see cref="Template" />.</summary>
    public const string KeyPlaceholder = "<api-key>";

    /// <summary>The shape of this instance's connection strings, with a placeholder for the key.</summary>
    public static string Template(string ingestBaseUrl) => Compose(ingestBaseUrl, KeyPlaceholder);

    private static string Compose(string ingestBaseUrl, string userInfo)
    {
        var uri = new Uri(ingestBaseUrl, UriKind.Absolute);
        var path = uri.AbsolutePath.TrimEnd('/');
        return $"{uri.Scheme}://{userInfo}@{uri.Authority}{path}";
    }
}
