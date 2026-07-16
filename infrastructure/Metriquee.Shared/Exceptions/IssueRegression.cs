namespace Metriquee.Shared.Exceptions;

/// <summary>
///     The regression rule for an exception issue: a <em>resolved</em> issue regresses when it recurs in a
///     different release than it was resolved in, when it was resolved without a release, or when the new
///     occurrence post-dates the fix.
///
///     This C# predicate is the source of truth for <em>detecting</em> a regression transition (the worker
///     reads the issue's pre-image on upsert and asks this). It deliberately mirrors the BSON
///     aggregation-pipeline predicate in <c>BatchLogReceivedConsumer.UpsertIssues</c>, which is the source of
///     truth for <em>writing</em> the new status atomically. Keep the two in sync.
/// </summary>
public static class IssueRegression
{
    /// <summary>
    ///     Given a <em>resolved</em> issue's resolution metadata and the recurring occurrence, returns whether
    ///     it should flip to <c>regressed</c>. The caller must have already established the prior status was
    ///     <c>resolved</c>.
    /// </summary>
    public static bool ShouldRegress(
        string? resolvedInRelease, DateTime? resolvedAt, string? eventRelease, DateTime eventLastSeen) =>
        resolvedInRelease is null
        || !string.Equals(resolvedInRelease, eventRelease, StringComparison.Ordinal)
        || eventLastSeen > (resolvedAt ?? DateTime.MinValue);
}
