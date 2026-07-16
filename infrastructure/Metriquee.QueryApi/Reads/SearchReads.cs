using System.Globalization;
using System.Text;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Core.Search;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using Microsoft.Extensions.Options;

namespace Metriquee.QueryApi.Reads;

/// <summary>
///     Full-text + filterable search over the worker-built <c>log-events</c> Elasticsearch index.
///     Every query is hard-scoped to the resolved app's <c>ApiKey</c> server-side, so an operator can
///     never read another app's telemetry. Results are sorted newest-first and paged with an opaque
///     <c>search_after</c> cursor that mirrors the rest of the API's cursor convention.
/// </summary>
public sealed class SearchReads(ElasticsearchClient client, IOptions<ElasticSearchSettings> settings)
{
    private string Index => settings.Value.Index;

    // The Elasticsearch .NET client serializes LogSearchDocument with its default camelCase field-name
    // inference, so the indexed fields are camelCase (timestamp, apiKey, searchText, …) — not the C#
    // PascalCase. Reference them the same way here. `Field` camelCases a property name; `Keyword` appends the
    // `.keyword` sub-field (present under both dynamic mapping and the worker's template) used for exact
    // match + sort on string fields.
    private static string Field(string name) => char.ToLowerInvariant(name[0]) + name[1..];
    private static string Keyword(string name) => Field(name) + ".keyword";

    public async Task<Paged<SearchHit>> SearchAsync(
        string apiKey, TimeRange range, string? q, string? eventType, string? path, string? method,
        StatusFilter? status, string? traceId, string? env, string? release,
        string? cursor, int limit, CancellationToken ct)
    {
        var hasText = !string.IsNullOrWhiteSpace(q);

        // Required scope + time window, plus any structured filters supplied. Exact-match terms (and the
        // sort tiebreaker) target the `.keyword` sub-field, which exists both under dynamic mapping and the
        // worker's index template — so search works with or without the template, no reindex needed.
        var filters = new List<Query>
        {
            new TermQuery { Field = Keyword(nameof(LogSearchReadModel.ApiKey)), Value = apiKey },
            new DateRangeQuery(Field(nameof(LogSearchReadModel.Timestamp)))
            {
                Gte = DateMath.Anchored(range.From.UtcDateTime),
                Lte = DateMath.Anchored(range.To.UtcDateTime)
            }
        };

        if (!string.IsNullOrWhiteSpace(eventType))
            filters.Add(new TermQuery { Field = Keyword(nameof(LogSearchReadModel.EventType)), Value = eventType.ToLowerInvariant() });
        if (!string.IsNullOrWhiteSpace(path))
            filters.Add(new TermQuery { Field = Keyword(nameof(LogSearchReadModel.Path)), Value = path });
        if (!string.IsNullOrWhiteSpace(method))
            filters.Add(new TermQuery { Field = Keyword(nameof(LogSearchReadModel.Method)), Value = method.ToUpperInvariant() });
        if (!string.IsNullOrWhiteSpace(traceId))
            filters.Add(new TermQuery { Field = Keyword(nameof(LogSearchReadModel.TraceId)), Value = traceId });
        if (!string.IsNullOrWhiteSpace(env))
            filters.Add(new TermQuery { Field = Keyword(nameof(LogSearchReadModel.Environment)), Value = env });
        if (!string.IsNullOrWhiteSpace(release))
            filters.Add(new TermQuery { Field = Keyword(nameof(LogSearchReadModel.Release)), Value = release });
        if (status is { } s)
            filters.Add(new NumberRangeQuery(Field(nameof(LogSearchReadModel.StatusCode))) { Gte = s.Min, Lte = s.Max });

        Query must = hasText
            ? new MatchQuery { Field = Field(nameof(LogSearchReadModel.SearchText)), Query = q! }
            : new MatchAllQuery();

        var request = new SearchRequest<LogSearchReadModel>(Index)
        {
            Size = limit + 1,
            TrackTotalHits = new TrackHits(false),
            Query = new BoolQuery { Filter = filters, Must = new List<Query> { must } },
            Sort = new List<SortOptions>
            {
                new FieldSort { Field = Field(nameof(LogSearchReadModel.Timestamp)), Order = SortOrder.Desc },
                new FieldSort { Field = Keyword(nameof(LogSearchReadModel.Id)), Order = SortOrder.Desc }
            }
        };

        if (hasText)
            request.Highlight = new Highlight
            {
                Fields = new Dictionary<Field, HighlightField>
                {
                    [Field(nameof(LogSearchReadModel.SearchText))] = new() { NumberOfFragments = 3, FragmentSize = 160 }
                }
            };

        if (TryDecodeCursor(cursor, out var afterTicks, out var afterId))
            request.SearchAfter = [FieldValue.Long(afterTicks), FieldValue.String(afterId)];

        var response = await client.SearchAsync<LogSearchReadModel>(request, ct);

        if (!response.IsValidResponse)
        {
            // No data has been indexed yet (index auto-creates on first write) → behave as "no results".
            if (response.ApiCallDetails?.HttpStatusCode == 404)
                return new Paged<SearchHit>([], null);

            throw new ElasticsearchUnavailableException(
                "Elasticsearch search failed.", response.ApiCallDetails?.OriginalException);
        }

        var hits = response.Hits.ToList();
        string? next = null;
        if (hits.Count > limit)
        {
            var last = hits[limit - 1];
            if (last.Source is { } src) next = EncodeCursor(src.Timestamp, src.Id);
            hits = hits.GetRange(0, limit);
        }

        return new Paged<SearchHit>(hits.Where(h => h.Source is not null).Select(Map).ToList(), next);
    }

    private static SearchHit Map(Hit<LogSearchReadModel> hit)
    {
        var d = hit.Source!;
        var highlights = hit.Highlight is not null
                         && hit.Highlight.TryGetValue(Field(nameof(LogSearchReadModel.SearchText)), out var frags)
            ? frags.ToList()
            : (IReadOnlyList<string>)[];

        return new SearchHit(
            d.Id, d.Timestamp, d.EventType, d.TraceId, d.Path, d.Method, d.StatusCode, d.DurationMs,
            d.ExceptionType, d.ExceptionMessage, d.Environment, d.Release, d.Host, highlights);
    }

    // Cursor = the last hit's sort tuple [Timestamp(epoch-ms), Id], base64url-encoded, matching the
    // sort order so the next page resumes via search_after.
    private static string EncodeCursor(DateTimeOffset timestamp, string id)
    {
        var raw = $"{timestamp.ToUnixTimeMilliseconds()}:{id}";
        return Base64Url.Encode(Encoding.UTF8.GetBytes(raw));
    }

    private static bool TryDecodeCursor(string? value, out long epochMillis, out string id)
    {
        epochMillis = 0;
        id = "";
        if (string.IsNullOrEmpty(value)) return false;

        try
        {
            var raw = Encoding.UTF8.GetString(Base64Url.Decode(value));
            var sep = raw.IndexOf(':');
            if (sep <= 0) return false;
            if (!long.TryParse(raw[..sep], NumberStyles.Integer, CultureInfo.InvariantCulture, out epochMillis))
                return false;

            id = raw[(sep + 1)..];
            return id.Length > 0;
        }
        catch
        {
            return false;
        }
    }
}
