using System.ComponentModel;
using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Models;
using Metriquee.QueryApi.Reads;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Contracts;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Metriquee.QueryApi.Mcp;

/// <summary>The tools that change something: for admins whose connection is not read-only.</summary>
[McpServerToolType]
public sealed class McpWriteTools(McpRequest request)
{
    private const string AppHelp = "App id or name, from list_apps. May be left out when there is only one app.";

    [McpServerTool(Name = "update_issue", Title = "Update an issue", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Resolves, ignores, reopens or assigns an exception group. Only the fields you pass change.")]
    public async Task<string> UpdateIssue(ExceptionIssueStore issues, CancellationToken ct,
        [Description("groupId from list_exceptions.")] string groupId,
        [Description(AppHelp)] string? app = null,
        [Description("open, resolved or ignored.")] string? status = null,
        [Description("Email of the person to assign, or an empty text to unassign.")] string? assignee = null,
        [Description("The release that has the fix, with status resolved.")] string? resolvedInRelease = null,
        [Description("With status ignored: until when, ISO 8601 UTC.")] DateTimeOffset? ignoredUntil = null)
    {
        if (status is null && assignee is null && resolvedInRelease is null && ignoredUntil is null)
            throw new McpException("Pass at least one field to change.");
        if (status is not null && !ExceptionIssueStore.IsValidStatus(status))
            throw new McpException("Status must be one of: open, resolved, ignored.");
        if (assignee?.Length > InputLimits.Email) throw new McpException("Parameter 'assignee' is too long.");
        if (resolvedInRelease?.Length > InputLimits.Name) throw new McpException("Parameter 'resolvedInRelease' is too long.");

        var id = request.App(app);
        var (type, message) = await DescribeAsync(issues, id, groupId, ct);
        var updated = await issues.ApplyAsync(id, groupId, type, message,
            new UpdateIssueRequest(status, assignee, resolvedInRelease, ignoredUntil, null),
            request.Caller.Operator.Email, ct);
        return McpRequest.Answer(ExceptionIssueStore.ToView(updated));
    }

    [McpServerTool(Name = "comment_on_issue", Title = "Comment on an issue", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Adds a comment to an exception group, under the signed-in person's name.")]
    public async Task<string> CommentOnIssue(ExceptionIssueStore issues, CancellationToken ct,
        [Description("groupId from list_exceptions.")] string groupId,
        [Description("The comment.")] string text, [Description(AppHelp)] string? app = null)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new McpException("Parameter 'text' is required.");
        if (text.Length > InputLimits.Comment)
            throw new McpException($"A comment can have at most {InputLimits.Comment} characters.");

        var id = request.App(app);
        var (type, message) = await DescribeAsync(issues, id, groupId, ct);
        var updated = await issues.AddCommentAsync(id, groupId, type, message, text.Trim(),
            request.Caller.Operator.Email, ct);
        return McpRequest.Answer(ExceptionIssueStore.ToView(updated));
    }

    [McpServerTool(Name = "set_log_level", Title = "Change a log level", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Sets the lowest log level the running app sends for one category. Applies without a restart and replaces that category's rule; entries below the level are not recorded from then on.")]
    public async Task<string> SetLogLevel(RegisteredAppStore store, AppRegistryEvents events, CancellationToken ct,
        [Description("Trace, Debug, Information, Warning, Error, Critical or None.")] string level,
        [Description("Category prefix, for example MyApp.Orders. Empty for the app's default level.")] string category = "",
        [Description(AppHelp)] string? app = null)
    {
        var id = request.App(app);
        if (store.ByAppId(id) is not { } registered) throw new McpException("No such app.");

        // Checked on its own first, which also gives the category in its stored form.
        if (!LogLevelRulesInput.TryNormalize([new LogLevelRuleView(category, level)], out var wanted, out var error))
            throw new McpException(error);
        var name = category.Trim().TrimEnd('*').TrimEnd('.');
        var rule = wanted.First(r => r.Category == name);
        var merged = registered.EffectiveLogLevels.Where(r => r.Category != name).Append(rule)
            .Select(r => new LogLevelRuleView(r.Category, r.Level)).ToList();
        if (!LogLevelRulesInput.TryNormalize(merged, out var rules, out error)) throw new McpException(error);

        var updated = await store.SetLogLevelsAsync(id, rules, ct) ?? throw new McpException("No such app.");
        await events.PublishAsync(id, AppRegistryChanges.SettingsChanged, ct);
        return McpRequest.Answer(LogLevelRulesInput.View(updated));
    }

    private static async Task<(string Type, string Message)> DescribeAsync(ExceptionIssueStore issues, string appId,
        string groupId, CancellationToken ct) =>
        await issues.DescribeAsync(appId, groupId, ct) ?? throw new McpException($"No exception group '{groupId}'.");
}
