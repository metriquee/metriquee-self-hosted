using System.Net.Http.Headers;
using System.Text;
using Metriquee.WorkerService.Configuration;
using Microsoft.Extensions.Options;

namespace Metriquee.WorkerService.Search;

/// <summary>
///     Ensures the index template behind the <c>log-events</c> data stream exists before the consumer starts
///     indexing. Every app writes to this one data stream; the <c>appId</c> keyword field scopes each query to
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
    IOptions<ElasticSearchSettings> settings, ILogger<ElasticIndexInitializer> logger) : IHostedService
{
    public const string DataStream = "log-events";
    private const string TemplateName = "log-events";

    // Field names are camelCase to match how the Elasticsearch .NET client serializes LogSearchDocument
    // (its default field-name inference lowercases the first letter; the timestamp is renamed to
    // @timestamp), which is also how the query API's SearchReads references them. Keep these three in
    // agreement, or search filters/sort silently miss. Priority 200 puts it above the built-in templates.
    private static string TemplateBody =>
        """
        {
          "index_patterns": ["log-events"],
          "data_stream": {},
          "priority": 200,
          "template": {
            "mappings": {
              "properties": {
                "@timestamp":       { "type": "date" },
                "searchText":       { "type": "text" },
                "exceptionMessage": { "type": "text" },
                "statusCode":       { "type": "integer" },
                "durationMs":       { "type": "long" },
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
                logger.LogInformation("Elasticsearch index template '{Template}' ensured for data stream '{Stream}'",
                    TemplateName, DataStream);
            else
                logger.LogWarning(
                    "Failed to ensure Elasticsearch index template '{Template}' ({Status}); search indexing " +
                    "will fail until it exists", TemplateName, (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Could not create Elasticsearch index template '{Template}'; search indexing will fail until it exists",
                TemplateName);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
