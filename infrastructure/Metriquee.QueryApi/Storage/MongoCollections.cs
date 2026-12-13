using MongoDB.Driver;

namespace Metriquee.QueryApi.Storage;

/// <summary>Collection names (must match what Metriquee.WorkerService writes) + typed accessors.</summary>
public sealed class MongoCollections(IMongoDatabase database)
{
    public const string HttpEvents = "http_events";
    public const string HttpBodies = "http_bodies";
    public const string ExceptionEvents = "exception_events";
    public const string ExceptionIssues = "exception_issues";
    public const string MetricsEvents = "metrics_events";
    public const string HealthEvents = "health_events";
    public const string SdkDrops = "sdk_drops";
    public const string LogEvents = "log_events";

    public IMongoDatabase Database { get; } = database;

    public IMongoCollection<HttpEventReadModel> Http => Database.GetCollection<HttpEventReadModel>(HttpEvents);

    public IMongoCollection<HttpBodyReadModel> Bodies => Database.GetCollection<HttpBodyReadModel>(HttpBodies);

    public IMongoCollection<ExceptionEventReadModel> Exceptions =>
        Database.GetCollection<ExceptionEventReadModel>(ExceptionEvents);

    public IMongoCollection<ExceptionIssueReadModel> Issues =>
        Database.GetCollection<ExceptionIssueReadModel>(ExceptionIssues);

    public IMongoCollection<LogEventReadModel> Logs => Database.GetCollection<LogEventReadModel>(LogEvents);

    public IMongoCollection<HealthEventReadModel> Health => Database.GetCollection<HealthEventReadModel>(HealthEvents);
}