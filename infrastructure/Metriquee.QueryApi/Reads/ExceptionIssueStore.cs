using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Storage;
using Metriquee.Shared.Exceptions;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Reads;

/// <summary>
///     Operator-driven workflow writes on the <c>exception_issues</c> collection (status / assignee /
///     resolution / comments). Reads of issue state are merged into the group views by
///     <see cref="ExceptionReads" />; this type owns the mutations. Each write upserts by the issue key
///     (the group id), so it works even before the worker has created the row, and stamps
///     <c>UpdatedBy</c> from the authenticated operator (see <c>OperatorAuthFilter</c> / M0).
/// </summary>
public sealed class ExceptionIssueStore(MongoCollections collections)
{
    private static readonly string[] OperatorStatuses = ["open", "resolved", "ignored"];

    public static bool IsValidStatus(string status)
    {
        return OperatorStatuses.Contains(status.Trim().ToLowerInvariant());
    }

    /// <summary>The type and message of an app's issue, from its row or its latest occurrence; null when the app has no such issue.</summary>
    public async Task<(string Type, string Message)?> DescribeAsync(string appId, string issueKey, CancellationToken ct)
    {
        if (!IssueKey.IsWellFormed(issueKey)) return null;
        var issue = await collections.Issues.Find(x => x.IssueKey == issueKey && x.AppId == appId).FirstOrDefaultAsync(ct);
        if (issue is not null) return (issue.Type, issue.Message);
        var latest = await collections.Exceptions.Find(x => x.AppId == appId && x.IssueKey == issueKey)
            .SortByDescending(x => x.Timestamp).Limit(1).FirstOrDefaultAsync(ct);
        return latest is null ? null : (latest.Type, latest.Message);
    }

    public async Task<ExceptionIssueReadModel> ApplyAsync(
        string appId, string issueKey, string type, string message, UpdateIssueRequest req, string operatorEmail,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var b = Builders<ExceptionIssueReadModel>.Update;

        var updates = new List<UpdateDefinition<ExceptionIssueReadModel>>
        {
            b.SetOnInsert(x => x.AppId, appId),
            b.SetOnInsert(x => x.Type, type),
            b.SetOnInsert(x => x.Message, message),
            b.SetOnInsert(x => x.FirstSeen, now),
            b.SetOnInsert(x => x.LastSeen, now),
            b.SetOnInsert(x => x.Count, 0L),
            b.Set(x => x.UpdatedAt, now),
            b.Set(x => x.UpdatedBy, operatorEmail)
        };

        var status = req.Status?.Trim().ToLowerInvariant();
        switch (status)
        {
            case "resolved":
                updates.Add(b.Set(x => x.Status, "resolved"));
                updates.Add(b.Set(x => x.ResolvedAt, now));
                updates.Add(b.Set(x => x.ResolvedBy, operatorEmail));
                updates.Add(b.Set(x => x.ResolvedInRelease,
                    string.IsNullOrWhiteSpace(req.ResolvedInRelease) ? null : req.ResolvedInRelease.Trim()));
                break;
            case "ignored":
                updates.Add(b.Set(x => x.Status, "ignored"));
                updates.Add(b.Set(x => x.IgnoredUntil, req.IgnoredUntil));
                break;
            case "open":
                // Reopen: clear resolution + regression markers so it reads as a clean open issue.
                updates.Add(b.Set(x => x.Status, "open"));
                updates.Add(b.Set(x => x.ResolvedAt, (DateTimeOffset?)null));
                updates.Add(b.Set(x => x.ResolvedInRelease, (string?)null));
                updates.Add(b.Set(x => x.RegressedAt, (DateTimeOffset?)null));
                updates.Add(b.Set(x => x.RegressedInRelease, (string?)null));
                updates.Add(b.Set(x => x.IgnoredUntil, (DateTimeOffset?)null));
                break;
            default:
                // No status change requested — make sure a brand-new (upserted) row still has one.
                updates.Add(b.SetOnInsert(x => x.Status, "open"));
                break;
        }

        // null = leave unchanged; "" = clear.
        if (req.Assignee is not null)
            updates.Add(b.Set(x => x.AssigneeEmail, string.IsNullOrWhiteSpace(req.Assignee) ? null : req.Assignee.Trim()));
        if (req.LinkedIssueUrl is not null)
            updates.Add(b.Set(x => x.LinkedIssueUrl,
                string.IsNullOrWhiteSpace(req.LinkedIssueUrl) ? null : req.LinkedIssueUrl.Trim()));

        return await collections.Issues.FindOneAndUpdateAsync(
            x => x.IssueKey == issueKey,
            b.Combine(updates),
            new FindOneAndUpdateOptions<ExceptionIssueReadModel> { IsUpsert = true, ReturnDocument = ReturnDocument.After },
            ct);
    }

    public async Task<ExceptionIssueReadModel> AddCommentAsync(
        string appId, string issueKey, string type, string message, string text, string operatorEmail,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var b = Builders<ExceptionIssueReadModel>.Update;

        var update = b.Combine(
            b.SetOnInsert(x => x.AppId, appId),
            b.SetOnInsert(x => x.Type, type),
            b.SetOnInsert(x => x.Message, message),
            b.SetOnInsert(x => x.Status, "open"),
            b.SetOnInsert(x => x.FirstSeen, now),
            b.SetOnInsert(x => x.LastSeen, now),
            b.SetOnInsert(x => x.Count, 0L),
            b.Set(x => x.UpdatedAt, now),
            b.Set(x => x.UpdatedBy, operatorEmail),
            b.Push(x => x.Comments, new IssueCommentReadModel { Author = operatorEmail, Text = text, At = now }));

        return await collections.Issues.FindOneAndUpdateAsync(
            x => x.IssueKey == issueKey,
            update,
            new FindOneAndUpdateOptions<ExceptionIssueReadModel> { IsUpsert = true, ReturnDocument = ReturnDocument.After },
            ct);
    }

    public static IssueView ToView(ExceptionIssueReadModel m)
    {
        var comments = (m.Comments ?? [])
            .Select(c => new IssueComment(c.Author, c.Text, c.At))
            .ToList();

        return new IssueView(
            m.Status, m.AssigneeEmail, m.ResolvedInRelease, m.RegressedInRelease,
            m.ResolvedAt, m.IgnoredUntil, m.LinkedIssueUrl, comments, m.UpdatedAt, m.UpdatedBy);
    }
}
