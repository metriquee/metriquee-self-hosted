using Metriquee.Shared.Retention;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Storage;

/// <summary>Collection names (shared with Metriquee.WorkerService) + typed accessors.</summary>
public sealed class MongoCollections(IMongoDatabase database)
{
    public const string HttpEvents = TelemetryCollections.HttpEvents;
    public const string HttpBodies = TelemetryCollections.HttpBodies;
    public const string ExceptionEvents = TelemetryCollections.ExceptionEvents;
    public const string ExceptionIssues = TelemetryCollections.ExceptionIssues;
    public const string MetricsEvents = TelemetryCollections.MetricsEvents;
    public const string HealthEvents = TelemetryCollections.HealthEvents;
    public const string SdkDrops = TelemetryCollections.SdkDrops;
    public const string LogEvents = TelemetryCollections.LogEvents;
    public const string Spans = TelemetryCollections.Spans;

    public IMongoDatabase Database { get; } = database;

    public IMongoCollection<HttpEventReadModel> Http => Database.GetCollection<HttpEventReadModel>(HttpEvents);

    public IMongoCollection<HttpBodyReadModel> Bodies => Database.GetCollection<HttpBodyReadModel>(HttpBodies);

    public IMongoCollection<ExceptionEventReadModel> Exceptions =>
        Database.GetCollection<ExceptionEventReadModel>(ExceptionEvents);

    public IMongoCollection<ExceptionIssueReadModel> Issues =>
        Database.GetCollection<ExceptionIssueReadModel>(ExceptionIssues);

    public IMongoCollection<LogEventReadModel> Logs => Database.GetCollection<LogEventReadModel>(LogEvents);

    public IMongoCollection<SpanReadModel> SpanEvents => Database.GetCollection<SpanReadModel>(Spans);

    public IMongoCollection<HealthEventReadModel> Health => Database.GetCollection<HealthEventReadModel>(HealthEvents);
}