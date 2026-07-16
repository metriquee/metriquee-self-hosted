namespace Metriquee.QueryApi.Configuration;

public sealed class QueryLimitsSettings
{
    public const string SectionName = "QueryLimits";

    public int DefaultPageSize { get; init; } = 50;
    public int MaxPageSize { get; init; } = 200;
    public int MaxRangeDays { get; init; } = 31;
}