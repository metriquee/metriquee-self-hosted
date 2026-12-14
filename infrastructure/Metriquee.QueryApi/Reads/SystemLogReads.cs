using System.Text.RegularExpressions;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

/// <summary>One platform log entry as the System logs page shows it.</summary>
public sealed record SystemLogEntry(
    string Id,
    DateTimeOffset Timestamp,
    string Service,
    string Instance,
    string Level,
    string Category,
    string Message,
    string? ExceptionType,
    string? Exception,
    int? EventId,
    string? TraceId);

/// <summary>
///     The platform services' own logs (<c>system_logs</c>, written by each service, kept 7 days), newest first
///     with a keyset cursor. Filters: service, minimum level, and text (case-insensitive, in the message, the
///     category and the exception).
/// </summary>
public sealed class SystemLogReads(MongoCollections collections)
{
    public static readonly IReadOnlyList<string> Services =
        ["ingest-api", "query-api", "worker-service", SystemLogs.Dashboard];

    public async Task<Paged<SystemLogEntry>> ListAsync(TimeRange range, string? service, string? minLevel,
        string? text, Cursor? cursor, int limit, CancellationToken ct)
    {
        var fb = Builders<SystemLogDocument>.Filter;
        var filters = new List<FilterDefinition<SystemLogDocument>>
        {
            fb.Gte(x => x.Timestamp, range.From.UtcDateTime),
            fb.Lte(x => x.Timestamp, range.To.UtcDateTime)
        };
        if (!string.IsNullOrEmpty(service)) filters.Add(fb.Eq(x => x.Service, service));
        if (minLevel is not null) filters.Add(fb.In(x => x.Level, LogLevels.AtLeast(minLevel)));
        if (!string.IsNullOrWhiteSpace(text))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(text.Trim()), "i");
            filters.Add(fb.Or(fb.Regex(x => x.Message, pattern), fb.Regex(x => x.Category, pattern),
                fb.Regex(x => x.Exception, pattern)));
        }

        if (cursor is { } c)
            filters.Add(fb.Or(
                fb.Lt(x => x.Timestamp, c.Timestamp.UtcDateTime),
                fb.And(fb.Eq(x => x.Timestamp, c.Timestamp.UtcDateTime), fb.Lt(x => x.Id, c.Id))));

        var docs = await collections.Database.GetCollection<SystemLogDocument>(SystemLogs.Collection)
            .Find(fb.And(filters))
            .Sort(Builders<SystemLogDocument>.Sort.Descending(x => x.Timestamp).Descending(x => x.Id))
            .Limit(limit + 1)
            .ToListAsync(ct);
        return Pager.Build(docs, limit, Map, d => new Cursor(new DateTimeOffset(d.Timestamp, TimeSpan.Zero), d.Id));
    }

    private static SystemLogEntry Map(SystemLogDocument d) => new(
        d.Id.ToString(), new DateTimeOffset(DateTime.SpecifyKind(d.Timestamp, DateTimeKind.Utc)), d.Service, d.Instance,
        d.Level, d.Category, d.Message, d.ExceptionType, d.Exception, d.EventId, d.TraceId);
}
