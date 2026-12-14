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
///     Full-text + filterable search over the worker-built <c>log-events</c> data stream.
///     Every query is hard-scoped to the resolved app's <c>appId</c> server-side, so an operator can
///     never read another app's telemetry. Results are sorted newest-first and paged with an opaque
///     <c>search_after</c> cursor that mirrors the rest of the API's cursor convention.
/// </summary>
public sealed class SearchReads(ElasticsearchClient client, IOptions<ElasticSearchSettings> settings)
{
    private string Index => settings.Value.Index;

    // The Elasticsearch .NET client serializes LogSearchDocument with its default camelCase field-name
    // inference, so the indexed fields are camelCase (appId, searchText, …) — not the C# PascalCase — and
    // the event time is @timestamp. Reference them the same way here. `Field` camelCases a property name;
    // `Keyword` appends the `.keyword` sub-field the worker's template adds to text fields, used for exact
    // match + sort. appId and id are plain keyword fields.
    private const string TimestampField = "@timestamp";
    private static string Field(string name) => char.ToLowerInvariant(name[0]) + name[1..];
    private static string Keyword(string name) => Field(name) + ".keyword";

    /// <summary>The kinds of documents in the index (metrics are not indexed).</summary>
    public static readonly IReadOnlyList<string> EventTypes = ["http", "exception", "log", "health"];

    /// <param name="eventTypes">The kinds to return; null for all of them.</param>
    /// <param name="logLevels">The levels a log hit must have; null for every level. Other kinds are not affected.</param>
    public async Task<Paged<SearchHit>> SearchAsync(
        string appId, TimeRange range, string? q, IReadOnlyList<string>? eventTypes,
        IReadOnlyList<string>? logLevels, string? path, string? method,
        StatusFilter? status, string? traceId, string? env, string? release,
        string? cursor, int limit, CancellationToken ct)
    {
        var hasText = !string.IsNullOrWhiteSpace(q);

        // Required scope + time window, plus any structured filters supplied. Exact-match terms on text
        // fields target their `.keyword` sub-field from the worker's index template.
        var filters = new List<Query>
        {
            new TermQuery { Field = Field(nameof(LogSearchReadModel.AppId)), Value = appId },
            new DateRangeQuery(TimestampField)
            {
                Gte = DateMath.Anchored(range.From.UtcDateTime),
                Lte = DateMath.Anchored(range.To.UtcDateTime)
            }
        };

        // One clause per kind; a log hit must also have one of the levels.
        var kinds = (eventTypes ?? EventTypes).Select(type =>
        {
            Query kind = new TermQuery { Field = Keyword(nameof(LogSearchReadModel.EventType)), Value = type };
            return type == "log" && logLevels is not null
                ? new BoolQuery
                {
                    Filter =
                    [
                        kind,
                        new TermsQuery
                        {
                            Field = Keyword(nameof(LogSearchReadModel.Level)),
                            Terms = new TermsQueryField(logLevels.Select(FieldValue.String).ToArray())
                        }
                    ]
                }
                : kind;
        }).ToList();
        filters.Add(new BoolQuery { Should = kinds, MinimumShouldMatch = 1 });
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
                new FieldSort { Field = TimestampField, Order = SortOrder.Desc },
                new FieldSort { Field = Field(nameof(LogSearchReadModel.Id)), Order = SortOrder.Desc }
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
            // No data has been indexed yet (the data stream is created on first write) → behave as "no results".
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
            d.ExceptionType, d.ExceptionMessage, d.Environment, d.Release, d.Host, highlights, d.Level, d.Category);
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
