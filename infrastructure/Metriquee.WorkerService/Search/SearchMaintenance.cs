using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Metriquee.Shared.Retention;

namespace Metriquee.WorkerService.Search;

/// <summary>
///     Deletes documents from the shared <c>log-events</c> data stream: an app's documents older than its
///     retention (the nightly cleanup and a retention change) or all of an app's documents (app deletion).
///     Elasticsearch has no per-document TTL, so this is how retention reaches search.
/// </summary>
public sealed class SearchMaintenance(IHttpClientFactory httpClientFactory, ILogger<SearchMaintenance> logger)
{
    public const string HttpClientName = "elasticsearch";

    /// <summary>Deletes the app's documents of every kind that has a limit and is older than it. Returns the count.</summary>
    public async Task<long> DeleteExpiredAsync(string appId, RetentionPolicy retention, CancellationToken ct)
    {
        var expired = new JsonArray();
        foreach (var kind in Enum.GetValues<RetentionKind>())
        {
            if (retention.DaysFor(kind) is not { } days) continue;
            expired.Add(new JsonObject
            {
                ["bool"] = new JsonObject
                {
                    ["filter"] = new JsonArray
                    {
                        new JsonObject { ["term"] = new JsonObject { ["eventType.keyword"] = TelemetryCollections.SearchEventType(kind) } },
                        new JsonObject { ["range"] = new JsonObject { ["@timestamp"] = new JsonObject { ["lt"] = $"now-{days}d" } } }
                    }
                }
            });
        }

        if (expired.Count == 0) return 0;
        return await DeleteByQueryAsync(new JsonObject
        {
            ["bool"] = new JsonObject
            {
                ["filter"] = new JsonArray { AppFilter(appId) },
                ["should"] = expired,
                ["minimum_should_match"] = 1
            }
        }, ct);
    }

    /// <summary>Deletes every document of the app. Returns the count.</summary>
    public Task<long> DeleteAppAsync(string appId, CancellationToken ct) =>
        DeleteByQueryAsync(new JsonObject { ["bool"] = new JsonObject { ["filter"] = new JsonArray { AppFilter(appId) } } }, ct);

    private static JsonObject AppFilter(string appId) =>
        new() { ["term"] = new JsonObject { ["appId"] = appId } };

    private async Task<long> DeleteByQueryAsync(JsonObject query, CancellationToken ct)
    {
        // conflicts=proceed: a document indexed meanwhile is not an error. ignore_unavailable: before the
        // first write the data stream does not exist, and there is nothing to delete.
        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.PostAsJsonAsync(
            $"{ElasticIndexInitializer.DataStream}/_delete_by_query?conflicts=proceed&ignore_unavailable=true&slices=auto",
            new JsonObject { ["query"] = query }, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Elasticsearch delete_by_query failed with HTTP {(int)response.StatusCode}: {Trim(body)}");

        using var json = JsonDocument.Parse(body);
        var deleted = json.RootElement.TryGetProperty("deleted", out var d) ? d.GetInt64() : 0;
        if (json.RootElement.TryGetProperty("failures", out var failures) && failures.GetArrayLength() > 0)
            logger.LogWarning("Elasticsearch delete_by_query reported {Count} failure(s): {Failures}",
                failures.GetArrayLength(), Trim(failures.GetRawText()));
        return deleted;
    }

    private static string Trim(string text) => text.Length > 500 ? text[..500] : text;
}
