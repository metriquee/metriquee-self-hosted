namespace Metriquee.QueryApi.Storage;

/// <summary>
///     Raised by <see cref="Reads.SearchReads" /> when an Elasticsearch query fails for transport or
///     cluster-level reasons (cluster down, timeout, server error). The storage-error middleware maps it
///     to a retryable <c>503</c>, matching how MongoDB outages are surfaced. An empty/missing index is
///     <em>not</em> an error — it is treated as "no results".
/// </summary>
public sealed class ElasticsearchUnavailableException(string message, Exception? inner = null)
    : Exception(message, inner);
