using System.Text;

namespace Metriquee.WorkerService.Search;

/// <summary>
///     Ensures the ILM policy and index template behind the <c>log-events</c> data stream exist before the
///     consumer starts indexing. The policy only rolls the stream over daily (or at 50 GB a shard); it never
///     deletes, because apps keep their data for different times: <see cref="Jobs.SearchRetentionService" />
///     deletes each app's expired documents nightly, and a day's backing index stays small to delete from. Every app writes to this one data stream; the <c>appId</c> keyword field scopes each query to
///     its app. The data stream itself is created by Elasticsearch on the first write. Explicit field types:
///     <c>searchText</c> analyzed <c>text</c>; <c>@timestamp</c> a <c>date</c>; numerics for status/duration;
///     <c>appId</c> and <c>id</c> plain keywords; every other filterable string <c>text</c> + a <c>keyword</c>
///     sub-field (which the query API's search reads target for exact match + sort). Sent as raw JSON to keep
///     the mapping self-evident.
///
///     Idempotent and best-effort: a template <c>PUT</c> with the same body is a no-op, and a failure is
///     logged but never blocks the worker.
/// </summary>
public sealed class ElasticIndexInitializer(
    IHttpClientFactory httpClientFactory, ILogger<ElasticIndexInitializer> logger) : IHostedService
{
    public const string DataStream = "log-events";
    private const string TemplateName = "log-events";
    private const string PolicyName = "log-events";

    private static string PolicyBody =>
        """
        {
          "policy": {
            "phases": {
              "hot": {
                "actions": {
                  "rollover": { "max_age": "1d", "max_primary_shard_size": "50gb" }
                }
              }
            }
          }
        }
        """;

    // Field names are camelCase to match how the Elasticsearch .NET client serializes LogSearchDocument
    // (its default field-name inference lowercases the first letter; the timestamp is renamed to
    // @timestamp), which is also how the query API's SearchReads references them. Keep these three in
    // agreement, or search filters/sort silently miss. Priority 200 puts it above the built-in templates.
    // The stack runs one Elasticsearch node, so a replica could never be placed: without 0 replicas the
    // cluster stays yellow for good (System status would always show Elasticsearch degraded).
    private static string TemplateBody =>
        """
        {
          "index_patterns": ["log-events"],
          "data_stream": {},
          "priority": 200,
          "template": {
            "settings": {
              "index.lifecycle.name": "log-events",
              "index.number_of_replicas": 0
            },
            "mappings": {
              "properties": {
                "@timestamp":       { "type": "date" },
                "searchText":       { "type": "text" },
                "exceptionMessage": { "type": "text" },
                "statusCode":       { "type": "integer" },
                "durationMs":       { "type": "double" },
                "memoryBytes":      { "type": "long" },
                "cpuPercent":       { "type": "double" },
                "id":             { "type": "keyword" },
                "appId":          { "type": "keyword" },
                "eventType":      { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 64 } } },
                "traceId":        { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "path":           { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 2048 } } },
                "method":         { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 16 } } },
                "environment":    { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "release":        { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "host":           { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "exceptionType":  { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 512 } } },
                "healthCategory": { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "healthStatus":   { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 64 } } },
                "level":          { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 32 } } },
                "category":       { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 512 } } }
              }
            }
          }
        }
        """;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(SearchMaintenance.HttpClientName);
        await PutAsync(http, $"_ilm/policy/{PolicyName}", PolicyBody, "ILM policy", cancellationToken);
        await PutAsync(http, $"_index_template/{TemplateName}", TemplateBody, "index template", cancellationToken);
    }

    private async Task PutAsync(HttpClient http, string path, string body, string what, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await http.PutAsync(path, content, ct);

            if (response.IsSuccessStatusCode)
                logger.LogInformation("Elasticsearch {What} '{Path}' ensured for data stream '{Stream}'", what, path,
                    DataStream);
            else
                logger.LogWarning("Failed to ensure Elasticsearch {What} '{Path}' ({Status}): {Body}", what, path,
                    (int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not ensure Elasticsearch {What} '{Path}'; search indexing may fail until it exists",
                what, path);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
