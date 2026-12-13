using Metriquee.Shared.Retention;
using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Apps;

/// <summary>
///     A registered app (Mongo collection <c>app_registry</c>, db <c>logging</c>). The <see cref="AppId" /> is
///     fixed for the app's lifetime and is the <c>_id</c>; every stored event carries it. The app can hold
///     several ingest keys at once, so a key can be replaced without stopping the app: create a new key,
///     deploy it, then revoke the old one.
/// </summary>
public sealed class RegisteredAppDocument
{
    [BsonId] public string AppId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public string Env { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public List<IngestKeyDocument> Keys { get; set; } = [];

    /// <summary>
    ///     <see cref="AppStatuses.Active" />, or <see cref="AppStatuses.Deleting" /> from the moment an operator
    ///     deletes the app until the app-delete job has removed its data and then the app itself.
    /// </summary>
    public string Status { get; set; } = AppStatuses.Active;

    [BsonIgnore] public bool IsDeleting => Status == AppStatuses.Deleting;

    /// <summary>
    ///     Whether request and response bodies are written to the search index (on by default). Off: bodies
    ///     are still stored and shown in a request's details, but Search does not find text in them.
    /// </summary>
    public bool IncludeBodiesInSearch { get; set; } = true;

    /// <summary>How long each kind of the app's telemetry is kept; set when the app is registered.</summary>
    public RetentionPolicy Retention { get; set; } = RetentionPolicy.Defaults;

    /// <summary>
    ///     Which of the app's <c>ILogger</c> entries the SDK sends: category prefix → minimum level. Null means
    ///     <see cref="LogLevelRuleDefaults.Rules" />. The SDK reads them from the ingest API every 60 s.
    /// </summary>
    public List<LogLevelRuleDocument>? LogLevels { get; set; }

    /// <summary>Raised by every change of <see cref="LogLevels" />; the ingest API's ETag for the SDK.</summary>
    public long LogLevelsVersion { get; set; }

    [BsonIgnore]
    public IReadOnlyList<LogLevelRuleDocument> EffectiveLogLevels => LogLevels ?? LogLevelRuleDefaults.Rules;
}

/// <summary>One log-level rule. The empty category is the default for every category no other rule matches.</summary>
public sealed class LogLevelRuleDocument
{
    public string Category { get; set; } = string.Empty;

    /// <summary>Trace, Debug, Information, Warning, Error, Critical or None (send nothing).</summary>
    public string Level { get; set; } = "Information";
}

public static class LogLevelRuleDefaults
{
    public const int MaxRules = 100;

    /// <summary>Levels a rule may use, lowest first; None sends nothing.</summary>
    public static readonly string[] Levels = ["Trace", "Debug", "Information", "Warning", "Error", "Critical", "None"];

    /// <summary>Information by default; Warning for Microsoft.* and System.* (the framework's own chatter).</summary>
    public static IReadOnlyList<LogLevelRuleDocument> Rules { get; } =
    [
        new() { Category = "", Level = "Information" },
        new() { Category = "Microsoft", Level = "Warning" },
        new() { Category = "System", Level = "Warning" }
    ];
}

/// <summary>One ingest key of an app. Only its hash and display prefix are stored.</summary>
public sealed class IngestKeyDocument
{
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Lowercase hex SHA-256 of the raw key (see <see cref="IngestKeys.Hash" />).</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>The first characters of the raw key, for telling keys apart in the dashboard.</summary>
    public string Prefix { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    /// <summary>Set when the key is revoked; a revoked key is rejected by the ingest API at once.</summary>
    public DateTime? RevokedAt { get; set; }

    /// <summary>Last time the ingest API accepted a batch with this key (updated at most once a minute).</summary>
    public DateTime? LastUsedAt { get; set; }

    [BsonIgnore] public bool IsActive => RevokedAt is null;
}

/// <summary>Which app and key an accepted ingest key belongs to.</summary>
public readonly record struct IngestKeyRef(string AppId, string KeyId);

public static class AppStatuses
{
    public const string Active = "active";
    public const string Deleting = "deleting";
}
