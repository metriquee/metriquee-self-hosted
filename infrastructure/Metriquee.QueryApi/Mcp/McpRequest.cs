using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Metriquee.QueryApi.Mcp;

/// <summary>Who calls <c>/mcp</c> and what the instance allows, resolved by <see cref="McpAccessMiddleware" />.</summary>
public sealed record McpCaller(OperatorContext Operator, McpSettings Settings, string ClientName)
{
    public const string ItemsKey = "metriquee.mcp";
}

/// <summary>What every tool needs: the app the caller means, the time range, the row limit and the answer format.</summary>
public sealed class McpRequest(IHttpContextAccessor accessor, AppRegistry registry, IOptions<QueryLimitsSettings> limits)
{
    private const int DefaultRows = 25;
    private const int MaxText = 2000;

    /// <summary>About 20,000 tokens: more than this fills an assistant's memory with one answer.</summary>
    private const int MaxAnswer = 80_000;

    // The answer is JSON for a model, never HTML, so nothing but JSON itself needs escaping.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public HttpContext Http => accessor.HttpContext ?? throw new InvalidOperationException("No MCP request.");

    public McpCaller Caller => (McpCaller)Http.Items[McpCaller.ItemsKey]!;

    public IReadOnlyList<RegisteredApp> Apps() =>
        registry.All.Where(a => Caller.Settings.AllowsApp(a.AppId)).ToList();

    /// <summary>The app by id or name; without one, the only app there is.</summary>
    public string App(string? app)
    {
        var apps = Apps();
        if (string.IsNullOrWhiteSpace(app))
            return apps.Count switch
            {
                1 => apps[0].AppId,
                0 => throw new McpException("No app is open to AI assistants on this instance."),
                _ => throw new McpException("Say which app: call list_apps and pass its id as 'app'.")
            };

        app = app.Trim();
        if (apps.FirstOrDefault(a => a.AppId == app) is { AppId: not null } byId) return byId.AppId;
        var named = apps.Where(a => string.Equals(a.Name, app, StringComparison.OrdinalIgnoreCase)).ToList();
        return named.Count switch
        {
            1 => named[0].AppId,
            0 => throw new McpException($"No app '{app}'. Call list_apps for the apps you can use."),
            _ => throw new McpException($"More than one app is named '{app}'. Call list_apps and pass the app's id.")
        };
    }

    /// <summary><paramref name="last" /> ("30m", "24h", "7d") or from/to; the last hour when nothing is given.</summary>
    public TimeRange Range(string? last, string? from, string? to)
    {
        if (!string.IsNullOrWhiteSpace(last))
        {
            if (!string.IsNullOrWhiteSpace(from) || !string.IsNullOrWhiteSpace(to))
                throw new McpException("Pass either 'last' or 'from'/'to', not both.");
            var now = DateTimeOffset.UtcNow;
            to = now.ToString("O", CultureInfo.InvariantCulture);
            from = (now - Span(last)).ToString("O", CultureInfo.InvariantCulture);
        }

        return TimeRange.TryParse(from, to, limits.Value.MaxRangeDays, out var range, out var error)
            ? range
            : throw new McpException(error!);
    }

    public int Rows(int? limit) =>
        Math.Clamp(limit ?? DefaultRows, 1, Math.Min(Caller.Settings.MaxRows, limits.Value.MaxPageSize));

    public static Cursor? Keyset(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor)) return null;
        return Cursor.TryDecode(cursor, out var c) ? c : throw new McpException("Parameter 'cursor' is not valid.");
    }

    /// <summary>The answer as JSON: nulls dropped, long texts cut, refused when it is too long altogether.</summary>
    public static string Answer(object value)
    {
        var node = JsonSerializer.SerializeToNode(value, Json)!;
        Shorten(node);
        var text = node.ToJsonString(Json);
        return text.Length <= MaxAnswer
            ? text
            : throw new McpException("The answer is too long. Use a smaller 'limit', a shorter time range or more filters.");
    }

    private static TimeSpan Span(string last)
    {
        var s = last.Trim().ToLowerInvariant();
        if (s.Length >= 2 && int.TryParse(s[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                          && n is > 0 and <= 100_000)
            switch (s[^1])
            {
                case 'm': return TimeSpan.FromMinutes(n);
                case 'h': return TimeSpan.FromHours(n);
                case 'd': return TimeSpan.FromDays(n);
            }

        throw new McpException("Parameter 'last' must look like 30m, 24h or 7d.");
    }

    private static void Shorten(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj.ToList())
                    if (Cut(value) is { } cut) obj[key] = cut;
                    else Shorten(value);
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                    if (Cut(array[i]) is { } cut) array[i] = cut;
                    else Shorten(array[i]);
                break;
        }
    }

    private static string? Cut(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > MaxText
            ? text[..MaxText] + $"… ({text.Length - MaxText} more characters)"
            : null;
}

/// <summary>At most <see cref="McpSettings.CallsPerMinute" /> tool calls a minute per person, per replica.</summary>
public sealed class McpThrottle : IDisposable
{
    private readonly PartitionedRateLimiter<(string Email, int Limit)> _limiter =
        PartitionedRateLimiter.Create<(string Email, int Limit), (string, int)>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, k => new FixedWindowRateLimiterOptions
            {
                PermitLimit = k.Item2,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    public bool TryCall(string email, int perMinute)
    {
        using var lease = _limiter.AttemptAcquire((email, perMinute));
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
