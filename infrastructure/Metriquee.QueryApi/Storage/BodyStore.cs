using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Storage;

/// <summary>Read model of <c>http_bodies</c>: the bodies of one HTTP event, keyed by the event's _id.</summary>
[BsonIgnoreExtraElements]
public sealed class HttpBodyReadModel
{
    [BsonId] public ObjectId Id { get; set; }
    public string AppId { get; set; } = "";
    public string? Request { get; set; }
    public string? Response { get; set; }
}

/// <summary>
///     Reads request/response bodies that the worker stored in Mongo <c>http_bodies</c>. Only the detail
///     view calls this; list queries never touch bodies.
/// </summary>
public sealed class BodyStore(MongoCollections collections)
{
    public async Task<HttpBodyReadModel?> FetchAsync(string appId, ObjectId eventId, CancellationToken ct)
    {
        return await collections.Bodies
            .Find(b => b.Id == eventId && b.AppId == appId)
            .FirstOrDefaultAsync(ct);
    }
}
