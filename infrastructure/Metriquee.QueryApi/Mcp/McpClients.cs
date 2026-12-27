using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Metriquee.QueryApi.Mcp;

/// <summary>Which redirect URIs an assistant may use, and whether a request's one is among them.</summary>
public static class McpRedirectUris
{
    // Editors that sign in through their own URL scheme.
    private static readonly string[] EditorSchemes = ["cursor", "vscode", "vscode-insiders", "windsurf"];

    /// <summary>https anywhere, http only on the person's own machine, or a known app's scheme.</summary>
    public static bool IsAcceptable(string? value)
    {
        if (value is null || value.Length > 2048 || !Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        if (uri.Fragment.Length > 0 || uri.UserInfo.Length > 0) return false;
        if (uri.Scheme == Uri.UriSchemeHttps) return true;
        if (uri.Scheme == Uri.UriSchemeHttp) return IsLoopback(uri);
        // RFC 8252: an app's own scheme is a reversed domain name, so it has a dot (com.example.app).
        return EditorSchemes.Contains(uri.Scheme) || uri.Scheme.Contains('.');
    }

    /// <summary>Exact match; on the person's own machine the port may differ (RFC 8252 section 7.3).</summary>
    public static bool Matches(IReadOnlyCollection<string> registered, string requested)
    {
        if (!IsAcceptable(requested)) return false;
        if (registered.Contains(requested, StringComparer.Ordinal)) return true;

        var uri = new Uri(requested);
        if (uri.Scheme != Uri.UriSchemeHttp) return false;
        return registered.Any(r => IsAcceptable(r) && new Uri(r) is var known && known.Scheme == Uri.UriSchemeHttp
                                   && known.Host == uri.Host && known.PathAndQuery == uri.PathAndQuery);
    }

    /// <summary>What the consent screen shows: where the person will be taken.</summary>
    public static string Describe(string value)
    {
        var uri = new Uri(value);
        if (uri.Scheme == Uri.UriSchemeHttps) return uri.IsDefaultPort ? uri.IdnHost : $"{uri.IdnHost}:{uri.Port}";
        return uri.Scheme == Uri.UriSchemeHttp ? "this computer" : $"the {uri.Scheme} app on this computer";
    }

    private static bool IsLoopback(Uri uri) => uri.Host is "localhost" or "127.0.0.1" or "[::1]";
}

/// <summary>An assistant asking for access, however it is known.</summary>
public sealed record McpClient(string ClientId, string Name, IReadOnlyList<string> RedirectUris, string? MetadataHost);

/// <summary>
///     Finds a client by its id: one that registered here, or, when the id is an https URL, the client's own
///     metadata document at that URL (Client ID Metadata Documents). The URL comes from outside, so the fetch only
///     goes to public addresses, follows no redirects and reads little.
/// </summary>
public sealed class McpClientResolver(McpOAuthStore store, IHttpClientFactory http, ILogger<McpClientResolver> logger)
{
    public const string HttpClientName = "mcp-client-metadata";
    public const int MaxNameLength = 80;
    public const int MaxRedirectUris = 20;
    private const int MaxDocumentBytes = 32 * 1024;

    /// <returns>The client, or why it cannot be used.</returns>
    public async Task<(McpClient? Client, string? Error)> FindAsync(string? clientId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(clientId) || clientId.Length > 2048) return (null, "The assistant did not say who it is.");
        if (!clientId.StartsWith("https://", StringComparison.Ordinal))
        {
            var known = await store.FindClientAsync(clientId, ct);
            return known is null
                ? (null, "This assistant is not registered here any more. Remove the connection in the assistant and add it again.")
                : (new McpClient(known.ClientId, known.Name, known.RedirectUris, null), null);
        }

        if (!Uri.TryCreate(clientId, UriKind.Absolute, out var uri) || uri.AbsolutePath == "/" || uri.UserInfo.Length > 0
            || uri.Fragment.Length > 0)
            return (null, "The assistant's identity address is not valid.");

        try
        {
            using var response = await http.CreateClient(HttpClientName)
                .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode != HttpStatusCode.OK)
                return (null, $"{uri.IdnHost} did not return the assistant's details.");

            var buffer = new byte[MaxDocumentBytes + 1];
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            var read = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
            if (read > MaxDocumentBytes) return (null, "The assistant's details are too large.");

            using var doc = JsonDocument.Parse(buffer.AsMemory(0, read));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "client_id") != clientId)
                return (null, "The assistant's details do not match its identity address.");

            var redirects = RedirectUris(root);
            if (redirects is null) return (null, "The assistant's details have no usable return address.");
            return (new McpClient(clientId, CleanName(Text(root, "client_name"), uri.IdnHost), redirects, uri.IdnHost), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
                                   || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Could not read MCP client metadata from {Host}", uri.IdnHost);
            return (null, $"Could not read the assistant's details from {uri.IdnHost}. This server needs outbound internet access for it.");
        }
    }

    /// <summary>The redirect URIs of a metadata document or registration; null when missing or not acceptable.</summary>
    public static List<string>? RedirectUris(JsonElement root)
    {
        if (!root.TryGetProperty("redirect_uris", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var uris = new List<string>();
        foreach (var item in list.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } value) uris.Add(value);
            else return null;
        return uris.Count is 0 or > MaxRedirectUris || !uris.All(McpRedirectUris.IsAcceptable) ? null : uris;
    }

    public static string CleanName(string? name, string fallback)
    {
        var clean = new string((name ?? "").Where(c => !char.IsControl(c) &&
            char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
        if (clean.Length == 0) return fallback;
        return clean.Length > MaxNameLength ? clean[..MaxNameLength] : clean;
    }

    public static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Connects only to public addresses, checked on the address actually used (so DNS cannot trick it).</summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            var allowed = addresses.Where(IsPublic).ToArray();
            if (allowed.Length == 0)
                throw new HttpRequestException("The host has no public address.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                if (ex is SocketException) throw new HttpRequestException("Could not connect.", ex);
                throw;
            }
        }
    };

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return !(b[0] is 0 or 10 or 127 or >= 224
                     || (b[0] == 100 && b[1] is >= 64 and <= 127)
                     || (b[0] == 169 && b[1] == 254)
                     || (b[0] == 172 && b[1] is >= 16 and <= 31)
                     || (b[0] == 192 && b[1] == 168)
                     || (b[0] == 192 && b[1] == 0 && b[2] is (0 or 2))
                     || (b[0] == 198 && b[1] is (18 or 19)));
        // Global unicast only (2000::/3), without the ranges that wrap an IPv4 address (6to4, Teredo).
        return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
    }
}
