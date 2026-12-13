namespace Metriquee.Shared.Apps;

public sealed class AppRegistryOptions
{
    public required string ConnectionString { get; init; }
    public required string Database { get; init; }
    public string Collection { get; init; } = "app_registry";

    /// <summary>
    ///     Fallback full reload of the key cache. Changes normally reach the cache at once through the
    ///     <c>app-registry</c> RabbitMQ event (see <see cref="AppRegistryChangeListener" />); this interval
    ///     only covers an event that was missed, for example while RabbitMQ was unreachable.
    /// </summary>
    public int RefreshSeconds { get; init; } = 300;
}
