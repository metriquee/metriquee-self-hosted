using System.Text.RegularExpressions;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

/// <summary>
///     An app's log entries (<c>log_events</c>), newest first with a keyset cursor. Filters: minimum level or
///     a list of levels, category prefix, text (case-insensitive, in the message and the exception), trace id
///     and property equality (<c>name=value</c>).
/// </summary>
public sealed class LogReads(MongoCollections collections)
{
    public sealed record Filters(
        IReadOnlyList<string>? Levels = null,
        string? Category = null,
        string? Text = null,
        string? TraceId = null,
        IReadOnlyList<(string Name, string Value)>? Properties = null,
        string? Env = null,
        string? Release = null);

    public async Task<Paged<LogEntry>> ListAsync(string appId, TimeRange range, Filters f, Cursor? cursor,
        int limit, CancellationToken ct)
    {
        var fb = Builders<LogEventReadModel>.Filter;
        var filters = new List<FilterDefinition<LogEventReadModel>>
        {
            fb.Eq(x => x.AppId, appId),
            fb.Gte(x => x.Timestamp, range.From),
            fb.Lte(x => x.Timestamp, range.To)
        };

        if (f.Levels is { Count: > 0 }) filters.Add(fb.In(x => x.Level, f.Levels));
        if (!string.IsNullOrWhiteSpace(f.Category))
            filters.Add(fb.Regex(x => x.Category,
                new BsonRegularExpression("^" + Regex.Escape(f.Category.Trim()))));
        if (!string.IsNullOrWhiteSpace(f.Text))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(f.Text.Trim()), "i");
            filters.Add(fb.Or(fb.Regex(x => x.Message, pattern), fb.Regex(x => x.Exception, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(f.TraceId)) filters.Add(fb.Eq(x => x.TraceId, f.TraceId.Trim()));
        if (!string.IsNullOrEmpty(f.Env)) filters.Add(fb.Eq(x => x.Environment, f.Env));
        if (!string.IsNullOrEmpty(f.Release)) filters.Add(fb.Eq(x => x.Release, f.Release));
        foreach (var (name, value) in f.Properties ?? [])
            filters.Add(fb.Eq($"Properties.{name}", value));

        if (cursor is { } c)
            filters.Add(fb.Or(
                fb.Lt(x => x.Timestamp, c.Timestamp),
                fb.And(fb.Eq(x => x.Timestamp, c.Timestamp), fb.Lt(x => x.Id, c.Id))));

        var sort = Builders<LogEventReadModel>.Sort.Descending(x => x.Timestamp).Descending(x => x.Id);
        var docs = await collections.Logs.Find(fb.And(filters)).Sort(sort).Limit(limit + 1).ToListAsync(ct);
        return Pager.Build(docs, limit, Map, d => new Cursor(d.Timestamp, d.Id));
    }

    /// <summary>The categories an app logged in the range (at most 500), for the filter suggestions.</summary>
    public async Task<IReadOnlyList<string>> CategoriesAsync(string appId, TimeRange range, CancellationToken ct)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", Agg.Match(appId, range)),
            new BsonDocument("$group", new BsonDocument("_id", "$Category")),
            new BsonDocument("$sort", new BsonDocument("_id", 1)),
            new BsonDocument("$limit", 500)
        };
        var docs = await collections.Logs.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct);
        return docs.Where(d => d["_id"].IsString).Select(d => d["_id"].AsString).ToList();
    }

    /// <summary>
    ///     Parses <c>name=value</c> property filters. Names become Mongo field paths, so only plain names
    ///     (letters, digits, <c>_</c>, <c>-</c>) are accepted.
    /// </summary>
    public static bool TryParseProperties(string[]? values, out List<(string Name, string Value)> properties,
        out string? error)
    {
        properties = [];
        error = null;
        foreach (var raw in values ?? [])
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var eq = raw.IndexOf('=');
            var name = eq > 0 ? raw[..eq].Trim() : "";
            if (name.Length == 0 || name.Length > 128 || !name.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-'))
            {
                error = $"Invalid property filter '{raw}'; use name=value.";
                return false;
            }

            properties.Add((name, raw[(eq + 1)..].Trim()));
        }

        return true;
    }

    private static LogEntry Map(LogEventReadModel d) => new(
        d.Id.ToString(), d.Timestamp, d.Level, d.Category, d.Message, d.MessageTemplate, d.EventId, d.EventName,
        d.Properties, d.ExceptionType, d.Exception, d.TraceId, d.SpanId, d.Environment, d.Release, d.Host);
}
