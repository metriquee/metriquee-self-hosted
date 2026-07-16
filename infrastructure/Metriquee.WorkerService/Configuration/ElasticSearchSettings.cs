namespace Metriquee.WorkerService.Configuration;

public sealed class ElasticSearchSettings
{
    public const string SectionName = "ElasticSearch";

    public required string Url { get; init; }
    public required string Username { get; init; }
    public required string Password { get; init; }
}