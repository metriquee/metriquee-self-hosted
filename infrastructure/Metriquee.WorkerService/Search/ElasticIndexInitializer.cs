using System.Net.Http.Headers;
using System.Text;
using Metriquee.WorkerService.Configuration;
using Microsoft.Extensions.Options;

namespace Metriquee.WorkerService.Search;

/// <summary>
///     Ensures an Elasticsearch index template exists for <c>log-events</c> before the consumer starts
///     indexing, so newly-created indices get explicit field types instead of relying on dynamic mapping:
///     <c>searchText</c> analyzed <c>text</c>; <c>timestamp</c> a <c>date</c>; numerics for status/duration;
///     and every filterable string kept as <c>text</c> + a <c>keyword</c> sub-field (which the query API's
///     search reads target for exact match + sort). Sent as raw JSON to keep the mapping self-evident.
///
///     Idempotent and best-effort: a template <c>PUT</c> with the same body is a no-op, and any failure is
///     logged but never blocks the worker (indexing still works via dynamic mapping). Templates apply only
///     at index creation, so a pre-existing <c>log-events</c> index keeps its mapping until reindexed —
///     harmless, because the query targets <c>.keyword</c> sub-fields that dynamic mapping also provides.
/// </summary>
public sealed class ElasticIndexInitializer(
    IOptions<ElasticSearchSettings> settings, ILogger<ElasticIndexInitializer> logger) : IHostedService
{
    private const string IndexPattern = "log-events";
    private const string TemplateName = "log-events";

    // Field names are camelCase to match how the Elasticsearch .NET client serializes LogSearchDocument
    // (its default field-name inference lowercases the first letter), which is also how the query API's
    // SearchReads references them. Keep these three in agreement, or search filters/sort silently miss.
    private static string TemplateBody =>
        """
        {
          "index_patterns": ["log-events"],
          "template": {
            "mappings": {
              "properties": {
                "searchText":       { "type": "text" },
                "exceptionMessage": { "type": "text" },
                "timestamp":        { "type": "date" },
                "statusCode":       { "type": "integer" },
                "durationMs":       { "type": "long" },
                "memoryBytes":      { "type": "long" },
                "cpuPercent":       { "type": "double" },
                "id":             { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "apiKey":         { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "eventType":      { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 64 } } },
                "traceId":        { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "path":           { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 2048 } } },
                "method":         { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 16 } } },
                "environment":    { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "release":        { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "host":           { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "exceptionType":  { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 512 } } },
                "healthCategory": { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 256 } } },
                "healthStatus":   { "type": "text", "fields": { "keyword": { "type": "keyword", "ignore_above": 64 } } }
              }
            }
          }
        }
        """;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var cfg = settings.Value;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{cfg.Username}:{cfg.Password}"));
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);

            var url = $"{cfg.Url.TrimEnd('/')}/_index_template/{TemplateName}";
            using var content = new StringContent(TemplateBody, Encoding.UTF8, "application/json");
            using var response = await http.PutAsync(url, content, cancellationToken);

            if (response.IsSuccessStatusCode)
                logger.LogInformation("Elasticsearch index template '{Template}' ensured for '{Index}'",
                    TemplateName, IndexPattern);
            else
                logger.LogWarning(
                    "Failed to ensure Elasticsearch index template '{Template}' ({Status}); falling back to " +
                    "dynamic mapping", TemplateName, (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Could not create Elasticsearch index template '{Template}'; indexing continues with dynamic mapping",
                TemplateName);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
