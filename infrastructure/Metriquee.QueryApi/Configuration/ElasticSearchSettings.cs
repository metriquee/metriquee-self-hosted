namespace Metriquee.QueryApi.Configuration;

/// <summary>Connection settings for the Elasticsearch cluster the worker indexes search docs into.</summary>
public sealed class ElasticSearchSettings
{
    public const string SectionName = "ElasticSearch";

    public required string Url { get; init; }
    public required string Username { get; init; }
    public required string Password { get; init; }

    /// <summary>The index the worker writes <c>LogSearchDocument</c>s to.</summary>
    public string Index { get; init; } = "log-events";
}
