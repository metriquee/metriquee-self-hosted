using Metriquee.Shared.Retention;
using Microsoft.Extensions.Options;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Mcp;

/// <summary>The <c>Mcp</c> configuration section.</summary>
public sealed class McpOptions
{
    public const string SectionName = "Mcp";

    /// <summary>Whether MCP is on until a superadmin saves the MCP settings; after that the saved value counts.</summary>
    public bool Enabled { get; init; }
}

/// <summary>What AI assistants may do on this instance; one document in <c>platform_settings</c>.</summary>
public sealed class McpSettings
{
    public const int DefaultCallsPerMinute = 60;
    public const int MaxCallsPerMinute = 600;
    public const int DefaultMaxRows = 50;

    [BsonId] public string Id { get; set; } = McpSettingsStore.DocumentId;
    public bool Enabled { get; set; }

    /// <summary>Tools a superadmin turned off, by name. A tool added by an update starts on.</summary>
    public List<string> DisabledTools { get; set; } = [];

    /// <summary>True: every app, including ones added later. False: only <see cref="AppIds" />.</summary>
    public bool AllApps { get; set; } = true;

    public List<string> AppIds { get; set; } = [];

    /// <summary>Tool calls one person may make per minute (per API replica).</summary>
    public int CallsPerMinute { get; set; } = DefaultCallsPerMinute;

    /// <summary>The most rows one tool answer may hold.</summary>
    public int MaxRows { get; set; } = DefaultMaxRows;

    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    public bool AllowsApp(string appId) => AllApps || AppIds.Contains(appId);
}

public sealed class McpSettingsStore(IMongoDatabase database, IOptions<McpOptions> options)
{
    public const string DocumentId = "mcp";

    private readonly IMongoCollection<McpSettings> _collection =
        database.GetCollection<McpSettings>(PlatformSettingsStore.CollectionName);

    public async Task<McpSettings> GetAsync(CancellationToken ct) =>
        await _collection.Find(s => s.Id == DocumentId).FirstOrDefaultAsync(ct)
        ?? new McpSettings { Enabled = options.Value.Enabled };

    public async Task SaveAsync(McpSettings settings, CancellationToken ct) =>
        await _collection.ReplaceOneAsync(s => s.Id == DocumentId, settings, new ReplaceOptions { IsUpsert = true }, ct);
}
