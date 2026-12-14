using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.Shared.Retention;

/// <summary>Instance-wide settings in the <c>platform_settings</c> collection, one document per setting.</summary>
public sealed class PlatformSettingsStore(IMongoDatabase database)
{
    public const string CollectionName = "platform_settings";
    private const string RetentionDefaultsId = "retention-defaults";

    private IMongoCollection<RetentionDefaultsDocument> Collection =>
        database.GetCollection<RetentionDefaultsDocument>(CollectionName);

    /// <summary>The retention a new app starts with (7 / 30 / 7 / 7 / 7 days until changed).</summary>
    public async Task<RetentionPolicy> RetentionDefaultsAsync(CancellationToken ct)
    {
        var doc = await Collection.Find(d => d.Id == RetentionDefaultsId).FirstOrDefaultAsync(ct);
        return doc?.Retention ?? RetentionPolicy.Defaults;
    }

    public async Task SetRetentionDefaultsAsync(RetentionPolicy retention, CancellationToken ct)
    {
        await Collection.ReplaceOneAsync(d => d.Id == RetentionDefaultsId,
            new RetentionDefaultsDocument { Id = RetentionDefaultsId, Retention = retention },
            new ReplaceOptions { IsUpsert = true }, ct);
    }

    private sealed class RetentionDefaultsDocument
    {
        [BsonId] public string Id { get; set; } = string.Empty;
        public RetentionPolicy Retention { get; set; } = RetentionPolicy.Defaults;
    }
}
