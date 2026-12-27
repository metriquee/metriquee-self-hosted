using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Audit;

/// <summary>One recorded action (<c>audit_log</c>). Removed by a TTL index after <see cref="AuditLog.Keep" />.</summary>
public sealed class AuditEntryDocument
{
    [BsonId] public ObjectId Id { get; set; }
    public DateTime At { get; set; }
    public string Action { get; set; } = "";

    /// <summary>Who did it: the signed-in operator, or for a sign-in the account it was for. Null when unknown.</summary>
    [BsonIgnoreIfNull] public string? Actor { get; set; }

    /// <summary>What it was done to: an account email, an app id, a key id, a channel id.</summary>
    [BsonIgnoreIfNull] public string? Target { get; set; }

    [BsonIgnoreIfNull] public Dictionary<string, string?>? Details { get; set; }
    [BsonIgnoreIfNull] public string? Ip { get; set; }
    [BsonIgnoreIfNull] public string? UserAgent { get; set; }
    public DateTime ExpireAt { get; set; }
}

public sealed record AuditEntryView(
    string Id,
    DateTimeOffset At,
    string Action,
    string? Actor,
    string? Target,
    IReadOnlyDictionary<string, string?>? Details,
    string? Ip,
    string? UserAgent);

/// <summary>The actions the audit log records.</summary>
public static class AuditActions
{
    public const string Login = "auth.login";
    public const string LoginFailed = "auth.login_failed";
    public const string Logout = "auth.logout";
    public const string Registered = "auth.registered";
    public const string PasswordChanged = "auth.password_changed";
    public const string SessionsRevoked = "auth.sessions_revoked";
    public const string InviteAccepted = "auth.invite_accepted";
    public const string PasswordReset = "auth.password_reset";
    public const string TokenCreated = "auth.token_created";
    public const string TokenRevoked = "auth.token_revoked";

    public const string UserInvited = "user.invited";
    public const string InviteCancelled = "user.invite_cancelled";
    public const string ResetLinkCreated = "user.reset_link_created";
    public const string RoleChanged = "user.role_changed";
    public const string UserDeactivated = "user.deactivated";
    public const string UserReactivated = "user.reactivated";
    public const string UserDeleted = "user.deleted";

    public const string AppCreated = "app.created";
    public const string AppDeleted = "app.deleted";
    public const string KeyCreated = "app.key_created";
    public const string KeyRevoked = "app.key_revoked";
    public const string RetentionChanged = "app.retention_changed";
    public const string RetentionDefaultsChanged = "settings.retention_defaults_changed";
    public const string SsoSettingsChanged = "settings.sso_changed";

    public const string ChannelSecretsViewed = "alert.channel_secrets_viewed";

    public const string McpToolCall = "mcp.tool_call";
    public const string McpSettingsChanged = "mcp.settings_changed";
    public const string McpClientConnected = "mcp.client_connected";
    public const string McpClientRevoked = "mcp.client_revoked";

    public static readonly IReadOnlyList<string> All =
    [
        Login, LoginFailed, Logout, Registered, PasswordChanged, SessionsRevoked, InviteAccepted, PasswordReset,
        TokenCreated, TokenRevoked,
        UserInvited, InviteCancelled, ResetLinkCreated, RoleChanged, UserDeactivated, UserReactivated, UserDeleted,
        AppCreated, AppDeleted, KeyCreated, KeyRevoked, RetentionChanged, RetentionDefaultsChanged,
        SsoSettingsChanged,
        ChannelSecretsViewed,
        McpSettingsChanged, McpClientConnected, McpClientRevoked, McpToolCall
    ];
}

/// <summary>
///     Security-relevant actions on the instance (sign-ins, accounts and roles, apps and keys, retention, secret
///     reveals), kept one year and readable by superadmins. Writing never fails the action it records: a
///     storage error is logged (and so lands in System logs).
/// </summary>
public sealed class AuditLog(IMongoDatabase database, ILogger<AuditLog> logger, TimeProvider time)
{
    public const string CollectionName = "audit_log";
    public static readonly TimeSpan Keep = TimeSpan.FromDays(365);
    private const int MaxUserAgentLength = 200;

    private readonly IMongoCollection<AuditEntryDocument> _collection =
        database.GetCollection<AuditEntryDocument>(CollectionName);

    public IMongoCollection<AuditEntryDocument> Collection => _collection;

    /// <param name="actor">Who did it; defaults to the signed-in operator of the request.</param>
    public async Task WriteAsync(HttpContext http, string action, string? target = null,
        IReadOnlyDictionary<string, string?>? details = null, string? actor = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var userAgent = http.Request.Headers.UserAgent.ToString();
        var op = http.GetOperator();
        var entry = new AuditEntryDocument
        {
            Id = ObjectId.GenerateNewId(),
            At = now,
            Action = action,
            Actor = actor ?? op?.Email,
            Target = target,
            Details = details is { Count: > 0 } ? new Dictionary<string, string?>(details) : null,
            Ip = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = userAgent.Length == 0 ? null :
                userAgent.Length > MaxUserAgentLength ? userAgent[..MaxUserAgentLength] : userAgent,
            ExpireAt = now + Keep
        };
        // A request made with a personal API token or by an AI assistant says so.
        if (op?.TokenName is { } tokenName)
            (entry.Details ??= [])["via"] = $"API token \"{tokenName}\"";
        else if (op?.Via is { } via)
            (entry.Details ??= [])["via"] = via;

        try
        {
            // Not tied to the request: a client that disconnects must not lose the record.
            await _collection.InsertOneAsync(entry, cancellationToken: CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not write audit entry {Action} by {Actor} on {Target}", action, entry.Actor,
                target);
        }
    }

    /// <summary>Entries in the range, newest first, with a keyset cursor. Actor and target match exactly.</summary>
    public async Task<Paged<AuditEntryView>> ListAsync(TimeRange range, string? actor, string? action,
        string? target, Cursor? cursor, int limit, CancellationToken ct)
    {
        var fb = Builders<AuditEntryDocument>.Filter;
        var filters = new List<FilterDefinition<AuditEntryDocument>>
        {
            fb.Gte(x => x.At, range.From.UtcDateTime),
            fb.Lte(x => x.At, range.To.UtcDateTime)
        };
        if (!string.IsNullOrWhiteSpace(actor)) filters.Add(fb.Eq(x => x.Actor, actor.Trim().ToLowerInvariant()));
        if (!string.IsNullOrWhiteSpace(target)) filters.Add(fb.Eq(x => x.Target, target.Trim()));
        if (!string.IsNullOrWhiteSpace(action))
            // "user" matches every user.* action; a full name matches only itself.
            filters.Add(action.Contains('.')
                ? fb.Eq(x => x.Action, action)
                : fb.Regex(x => x.Action, new BsonRegularExpression("^" + System.Text.RegularExpressions.Regex.Escape(action) + "\\.")));
        if (cursor is { } c)
            filters.Add(fb.Or(
                fb.Lt(x => x.At, c.Timestamp.UtcDateTime),
                fb.And(fb.Eq(x => x.At, c.Timestamp.UtcDateTime), fb.Lt(x => x.Id, c.Id))));

        var docs = await _collection.Find(fb.And(filters))
            .Sort(Builders<AuditEntryDocument>.Sort.Descending(x => x.At).Descending(x => x.Id))
            .Limit(limit + 1)
            .ToListAsync(ct);
        return Pager.Build(docs, limit, Map, d => new Cursor(new DateTimeOffset(d.At, TimeSpan.Zero), d.Id));
    }

    public static async Task EnsureIndexesAsync(IMongoDatabase database, CancellationToken ct)
    {
        await database.GetCollection<AuditEntryDocument>(CollectionName).Indexes.CreateManyAsync(
        [
            new CreateIndexModel<AuditEntryDocument>(Builders<AuditEntryDocument>.IndexKeys.Ascending(x => x.ExpireAt),
                new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }),
            new CreateIndexModel<AuditEntryDocument>(Builders<AuditEntryDocument>.IndexKeys.Descending(x => x.At)),
            new CreateIndexModel<AuditEntryDocument>(Builders<AuditEntryDocument>.IndexKeys
                .Ascending(x => x.Actor).Descending(x => x.At)),
            new CreateIndexModel<AuditEntryDocument>(Builders<AuditEntryDocument>.IndexKeys
                .Ascending(x => x.Action).Descending(x => x.At))
        ], ct);
    }

    private static AuditEntryView Map(AuditEntryDocument d) => new(d.Id.ToString(),
        new DateTimeOffset(DateTime.SpecifyKind(d.At, DateTimeKind.Utc)), d.Action, d.Actor, d.Target, d.Details, d.Ip,
        d.UserAgent);
}
