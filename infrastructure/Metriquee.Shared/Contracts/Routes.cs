using System.Text.RegularExpressions;

namespace Metriquee.Shared.Contracts;

/// <summary>
///     The route an HTTP event is grouped under: the template the SDK sent ("/orders/{id}"), or, when the
///     request ran no routed endpoint, the path with id-like segments (numbers, GUIDs, long hex such as
///     ObjectIds) replaced by <c>{id}</c>, so "/orders/41" and "/orders/42" are one endpoint either way.
/// </summary>
public static partial class Routes
{
    public static string Of(string? route, string path) =>
        string.IsNullOrWhiteSpace(route) ? NormalizePath(path) : route.Trim();

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return "/";
        var segments = path.Split('/');
        for (var i = 0; i < segments.Length; i++)
            if (IdSegment().IsMatch(segments[i])) segments[i] = "{id}";
        return string.Join('/', segments);
    }

    [GeneratedRegex(@"^(\d+|[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}|[0-9a-fA-F]{16,})$")]
    private static partial Regex IdSegment();
}
