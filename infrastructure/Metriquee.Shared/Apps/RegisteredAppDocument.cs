using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Apps;

/// <summary>
///     A persisted, runtime-registered app (Mongo collection <c>app_registry</c>, db <c>logging</c>).
///     The <see cref="AppId" /> is the natural key (stored as <c>_id</c>). The raw <see cref="ApiKey" />
///     is kept here just like it already lives in config and in event documents.
/// </summary>
public sealed class RegisteredAppDocument
{
    [BsonId] public string AppId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string Env { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}