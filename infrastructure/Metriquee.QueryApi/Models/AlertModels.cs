namespace Metriquee.QueryApi.Models;

// ===== Alerting (M4) request/response DTOs =====
// Secret-bearing config (Telegram botToken, webhook secret) is write-only: accepted on create/update but
// never read back — views expose only a "…Set" boolean. On update, a secret field that is null is left
// unchanged; "" clears it; a value replaces it.

// ---- Channels ----
public sealed record ChannelConfigRequest(
    string? BotToken,
    string? ChatId,
    string? Url,
    string? Secret,
    Dictionary<string, string>? Headers);

public sealed record CreateChannelRequest(
    string Type,
    string Name,
    bool? Enabled,
    ChannelConfigRequest? Config);

public sealed record UpdateChannelRequest(
    string? Name,
    bool? Enabled,
    ChannelConfigRequest? Config);

public sealed record ChannelConfigView(
    string? ChatId,
    string? Url,
    Dictionary<string, string>? Headers,
    bool BotTokenSet,
    bool SecretSet);

public sealed record ChannelView(
    string Id,
    string Type,
    string Name,
    bool Enabled,
    ChannelConfigView Config,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? UpdatedBy);

// Result of POST /alerts/channels/{id}/test.
public sealed record TestChannelResult(bool Success, string? Error);

// ---- Rules ----
public sealed record CreateRuleRequest(
    string? AppId,
    string Name,
    bool? Enabled,
    string ConditionType,
    double? Threshold,
    int? WindowSeconds,
    string? EnvironmentFilter,
    string? Severity,
    List<string>? ChannelIds,
    int? CooldownSeconds);

public sealed record UpdateRuleRequest(
    string? Name,
    bool? Enabled,
    string? ConditionType,
    double? Threshold,
    int? WindowSeconds,
    string? EnvironmentFilter,
    string? Severity,
    List<string>? ChannelIds,
    int? CooldownSeconds);

public sealed record RuleView(
    string Id,
    string AppId,
    string Name,
    bool Enabled,
    string ConditionType,
    double? Threshold,
    int? WindowSeconds,
    string? EnvironmentFilter,
    string Severity,
    IReadOnlyList<string> ChannelIds,
    int CooldownSeconds,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? UpdatedBy);

// ---- History (M5) ----
// A fired (or recovered) alert and its per-channel delivery outcome, read most-recent-first per app.
public sealed record AlertHistoryView(
    string Id,
    string RuleId,
    string RuleName,
    string ConditionType,
    string Severity,
    string Summary,
    string? Observed,
    string? Environment,
    bool IsRecovery,
    DateTimeOffset FiredAt,
    IReadOnlyList<AlertDeliveryView> Deliveries);

public sealed record AlertDeliveryView(
    string ChannelId,
    string ChannelName,
    string Type,
    bool Success,
    string? Error);
