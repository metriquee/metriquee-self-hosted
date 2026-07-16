namespace Metriquee.Shared.Apps;

public sealed class AppRegistryOptions
{
    public required string ConnectionString { get; init; }
    public required string Database { get; init; }
    public string Collection { get; init; } = "app_registry";
    public int RefreshSeconds { get; init; } = 30;
}