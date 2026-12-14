using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Exceptions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

public sealed class ExceptionReads(MongoCollections collections)
{
    public async Task<Paged<ExceptionGroup>> GroupsAsync(
        string appId, TimeRange range, string? type, string? path, int offset, int limit, CancellationToken ct,
        string? env = null, string? release = null, string? status = null, string? assignee = null)
    {
        var extra = new List<BsonElement>();
        if (!string.IsNullOrEmpty(type)) extra.Add(new BsonElement("Type", type));
        if (!string.IsNullOrEmpty(path)) extra.Add(new BsonElement("Path", path));
        extra.AddRange(Agg.Dimensions(env, release));

        var stages = new List<BsonDocument>
        {
            new("$match", Agg.Match(appId, range, extra.ToArray())),
            new("$group", GroupStage())
        };
        stages.AddRange(IssueLookupStages());

        // Workflow filter (status / assignee) runs after the issue join but before paging, so the cursor
        // stays correct.
        var workflow = WorkflowMatch(status, assignee);
        if (workflow is not null) stages.Add(new BsonDocument("$match", workflow));

        stages.Add(new BsonDocument("$sort", new BsonDocument("lastSeen", -1)));
        stages.Add(new BsonDocument("$skip", offset));
        stages.Add(new BsonDocument("$limit", limit + 1));

        var results = await collections.Exceptions.Aggregate<BsonDocument>(stages, cancellationToken: ct)
            .ToListAsync(ct);

        string? next = null;
        if (results.Count > limit)
        {
            next = OffsetCursor.Encode(offset + limit);
            results = results.GetRange(0, limit);
        }

        return new Paged<ExceptionGroup>(results.Select(MapGroup).ToList(), next);
    }

    public async Task<ExceptionGroupDetail?> GroupDetailAsync(
        string appId, string groupId, TimeRange range, Cursor? cursor, int limit, CancellationToken ct,
        string? env = null, string? release = null)
    {
        if (!IssueKey.IsWellFormed(groupId)) return null;

        var headerExtra = new List<BsonElement> { new("IssueKey", groupId) };
        headerExtra.AddRange(Agg.Dimensions(env, release));

        var headerStages = new List<BsonDocument>
        {
            new("$match", Agg.Match(appId, range, headerExtra.ToArray())),
            new("$group", GroupStage())
        };
        headerStages.AddRange(IssueLookupStages());

        var header = (await collections.Exceptions.Aggregate<BsonDocument>(headerStages, cancellationToken: ct)
            .ToListAsync(ct)).FirstOrDefault();

        if (header is null) return null;

        var fb = Builders<ExceptionEventReadModel>.Filter;
        var filters = new List<FilterDefinition<ExceptionEventReadModel>>
        {
            fb.Eq(x => x.AppId, appId),
            fb.Eq(x => x.IssueKey, groupId),
            fb.Gte(x => x.Timestamp, range.From),
            fb.Lte(x => x.Timestamp, range.To)
        };
        if (!string.IsNullOrEmpty(env)) filters.Add(fb.Eq(x => x.Environment, env));
        if (!string.IsNullOrEmpty(release)) filters.Add(fb.Eq(x => x.Release, release));
        if (cursor is { } c)
            filters.Add(fb.Or(
                fb.Lt(x => x.Timestamp, c.Timestamp),
                fb.And(fb.Eq(x => x.Timestamp, c.Timestamp), fb.Lt(x => x.Id, c.Id))));

        var sort = Builders<ExceptionEventReadModel>.Sort.Descending(x => x.Timestamp).Descending(x => x.Id);
        var docs = await collections.Exceptions.Find(fb.And(filters)).Sort(sort).Limit(limit + 1).ToListAsync(ct);

        var page = Pager.Build(docs, limit, MapOccurrence, d => new Cursor(d.Timestamp, d.Id));
        return new ExceptionGroupDetail(MapGroup(header), page.Items, page.NextCursor, MapComments(header));
    }

    public async Task<IReadOnlyList<ExceptionOccurrence>> ByTraceAsync(string appId, string traceId,
        CancellationToken ct)
    {
        var docs = await collections.Exceptions
            .Find(x => x.AppId == appId && x.TraceId == traceId)
            .SortByDescending(x => x.Timestamp)
            .Limit(200)
            .ToListAsync(ct);

        return docs.Select(MapOccurrence).ToList();
    }

    // $lookup the persistent issue row by the group's IssueKey, flattening the single-element array to
    // an `issue` subdocument (null when no issue row exists yet — an untriaged group).
    private static IEnumerable<BsonDocument> IssueLookupStages()
    {
        yield return new BsonDocument("$lookup", new BsonDocument
        {
            { "from", MongoCollections.ExceptionIssues },
            { "localField", "_id" },
            { "foreignField", "_id" },
            { "as", "issue" }
        });
        yield return new BsonDocument("$set", new BsonDocument("issue", new BsonDocument("$first", "$issue")));
    }

    private static BsonDocument? WorkflowMatch(string? status, string? assignee)
    {
        var clauses = new List<BsonDocument>();

        if (!string.IsNullOrEmpty(assignee))
            clauses.Add(new BsonDocument("issue.AssigneeEmail", assignee));

        if (!string.IsNullOrEmpty(status))
        {
            var s = status.Trim().ToLowerInvariant();
            clauses.Add(s switch
            {
                // A group with no issue row is implicitly "open" (never triaged).
                "open" => new BsonDocument("$or", new BsonArray
                    { new BsonDocument("issue.Status", "open"), new BsonDocument("issue", BsonNull.Value) }),
                "unresolved" => new BsonDocument("$or", new BsonArray
                {
                    new BsonDocument("issue.Status", new BsonDocument("$in", new BsonArray { "open", "regressed" })),
                    new BsonDocument("issue", BsonNull.Value)
                }),
                _ => new BsonDocument("issue.Status", s) // resolved | ignored | regressed
            });
        }

        return clauses.Count switch
        {
            0 => null,
            1 => clauses[0],
            _ => new BsonDocument("$and", new BsonArray(clauses))
        };
    }

    private static BsonDocument GroupStage()
    {
        return new BsonDocument
        {
            // One group per issue (ExceptionFingerprint); its type and message are the latest occurrence's.
            { "_id", "$IssueKey" },
            { "latest", new BsonDocument("$top", new BsonDocument
            {
                { "sortBy", new BsonDocument("Timestamp", -1) },
                { "output", new BsonDocument { { "type", "$Type" }, { "message", "$Message" } } }
            }) },
            { "count", new BsonDocument("$sum", 1) },
            { "firstSeen", new BsonDocument("$min", "$Timestamp") },
            { "lastSeen", new BsonDocument("$max", "$Timestamp") },
            {
                "endpoints", new BsonDocument("$addToSet",
                    new BsonDocument { { "route", "$Route" }, { "method", "$Method" } })
            }
        };
    }

    private static ExceptionGroup MapGroup(BsonDocument r)
    {
        var latest = r["latest"].AsBsonDocument;
        var type = NullableString(latest, "type") ?? "";
        var message = NullableString(latest, "message") ?? "";

        var endpoints = r.GetValue("endpoints", new BsonArray()).AsBsonArray
            .Select(e => e.AsBsonDocument)
            .Select(e => new EndpointRef(NullableString(e, "route"), NullableString(e, "method")))
            .Where(e => e.Route is not null || e.Method is not null)
            .ToList();

        var issue = r.TryGetValue("issue", out var iv) ? iv : null;

        return new ExceptionGroup(
            r["_id"].AsString,
            type, message,
            r.GetValue("count", 0).ToInt64(),
            ToDto(r["firstSeen"]),
            ToDto(r["lastSeen"]),
            endpoints,
            MapIssueStatus(issue),
            IssueString(issue, "AssigneeEmail"),
            IssueString(issue, "ResolvedInRelease"),
            IssueString(issue, "RegressedInRelease"),
            IssueDate(issue, "IgnoredUntil"),
            IssueString(issue, "LinkedIssueUrl"));
    }

    private static IReadOnlyList<IssueComment> MapComments(BsonDocument header)
    {
        if (!header.TryGetValue("issue", out var iv) || iv.IsBsonNull) return [];
        var issue = iv.AsBsonDocument;
        if (!issue.TryGetValue("Comments", out var c) || c is not BsonArray arr) return [];

        return arr.Where(x => !x.IsBsonNull).Select(x => x.AsBsonDocument)
            .Select(d => new IssueComment(
                NullableString(d, "Author") ?? "",
                NullableString(d, "Text") ?? "",
                d.TryGetValue("At", out var at) && !at.IsBsonNull ? ToDto(at) : default))
            .ToList();
    }

    private static string MapIssueStatus(BsonValue? issue)
    {
        if (issue is null || issue.IsBsonNull) return "open";
        var d = issue.AsBsonDocument;
        return d.TryGetValue("Status", out var s) && !s.IsBsonNull ? s.AsString : "open";
    }

    private static string? IssueString(BsonValue? issue, string field)
    {
        if (issue is null || issue.IsBsonNull) return null;
        var d = issue.AsBsonDocument;
        return d.TryGetValue(field, out var v) && !v.IsBsonNull ? v.AsString : null;
    }

    private static DateTimeOffset? IssueDate(BsonValue? issue, string field)
    {
        if (issue is null || issue.IsBsonNull) return null;
        var d = issue.AsBsonDocument;
        return d.TryGetValue(field, out var v) && !v.IsBsonNull
            ? new DateTimeOffset(v.ToUniversalTime(), TimeSpan.Zero)
            : null;
    }

    private static ExceptionOccurrence MapOccurrence(ExceptionEventReadModel d)
    {
        return new ExceptionOccurrence(d.Id.ToString(), d.Timestamp, d.TraceId, d.Path, d.Method, d.Type, d.Message,
            d.StackTrace,
            MapInner(d.InnerException),
            d.Environment, d.Release, d.User, d.Tags, d.Handled);
    }

    private static InnerExceptionView? MapInner(InnerExceptionReadModel? inner)
    {
        return inner is null
            ? null
            : new InnerExceptionView(inner.Type, inner.Message, inner.StackTrace, MapInner(inner.InnerException));
    }

    private static DateTimeOffset ToDto(BsonValue v)
    {
        return new DateTimeOffset(v.ToUniversalTime(), TimeSpan.Zero);
    }

    private static string? NullableString(BsonDocument d, string field)
    {
        return d.TryGetValue(field, out var v) && !v.IsBsonNull ? v.AsString : null;
    }
}
