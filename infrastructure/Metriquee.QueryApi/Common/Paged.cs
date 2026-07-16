namespace Metriquee.QueryApi.Common;

/// <summary>Standard pagination envelope for list endpoints.</summary>
public sealed record Paged<T>(IReadOnlyList<T> Items, string? NextCursor);