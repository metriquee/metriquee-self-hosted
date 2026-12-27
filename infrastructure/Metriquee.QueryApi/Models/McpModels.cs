using System.ComponentModel.DataAnnotations;

namespace Metriquee.QueryApi.Models;

/// <summary>What the connect page needs. <c>Url</c> is the address an assistant is given.</summary>
public sealed record McpInfoResponse(bool Enabled, string Url);

public sealed record McpToolView(string Name, string Title, bool Write, string RequiredRole, bool Enabled);

public sealed record McpSettingsResponse(
    bool Enabled, string Url, IReadOnlyList<McpToolView> Tools, bool AllApps, IReadOnlyList<string> AppIds,
    int CallsPerMinute, int MaxRows, DateTime? UpdatedAt, string? UpdatedBy);

public sealed record McpSettingsRequest(
    bool Enabled, List<string>? DisabledTools, bool AllApps, List<string>? AppIds, int CallsPerMinute, int MaxRows);

/// <summary>
///     Something that may use MCP: an assistant connected over OAuth (<c>oauth</c>) or a personal API token that
///     has been used there (<c>token</c>).
/// </summary>
public sealed record McpConnectionView(
    string Kind, string Id, string Email, string Name, string? RedirectHost, bool ReadOnly, DateTime CreatedAt,
    DateTime? LastUsedAt, DateTime? ExpiresAt);

/// <summary>
///     The consent screen. When <c>RedirectUrl</c> is set there is nothing to ask: the request is not valid, and
///     the browser goes back to the assistant with the error.
/// </summary>
public sealed record McpConsentView(
    string ClientName, string? ClientHost, string RedirectHost, bool CanWrite, string? RedirectUrl);

public sealed record McpConsentRequest(
    bool Approve,
    bool ReadOnly,
    [property: StringLength(InputLimits.Url)] string? ClientId,
    [property: StringLength(InputLimits.Url)] string? RedirectUri,
    [property: StringLength(InputLimits.Short)] string? ResponseType,
    [property: StringLength(256)] string? CodeChallenge,
    [property: StringLength(InputLimits.Short)] string? CodeChallengeMethod,
    [property: StringLength(InputLimits.Url)] string? State,
    [property: StringLength(500)] string? Scope,
    [property: StringLength(InputLimits.Url)] string? Resource);

public sealed record McpConsentResult(string RedirectUrl);
