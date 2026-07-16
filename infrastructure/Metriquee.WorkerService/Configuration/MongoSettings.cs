namespace Metriquee.WorkerService.Configuration;

public sealed class MongoSettings
{
    public const string SectionName = "Mongo";

    public required string ConnectionString { get; init; }
    public required string Database { get; init; }
}