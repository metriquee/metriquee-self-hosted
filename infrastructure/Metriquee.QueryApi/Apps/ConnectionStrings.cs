namespace Metriquee.QueryApi.Apps;

public static class ConnectionStrings
{
    // Combines the collector ingest URL and the ingest key into one connection string:
    // scheme://<apiKey>@host[:port][/path]. The agent splits it back into BaseUrl + ApiKey.
    public static string Build(string ingestBaseUrl, string apiKey)
    {
        var uri = new Uri(ingestBaseUrl, UriKind.Absolute);
        var path = uri.AbsolutePath.TrimEnd('/');
        return $"{uri.Scheme}://{Uri.EscapeDataString(apiKey)}@{uri.Authority}{path}";
    }
}
