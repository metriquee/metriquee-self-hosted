using Metriquee.Shared.Configuration;
using RabbitMQ.Client;

namespace Metriquee.Shared.Services;

/// <summary>
///     The exchanges and queues Metriquee uses, declared the same way by whoever touches them first. The
///     publishers declare the work queues too: a message published before the worker ever ran is then
///     stored instead of being dropped as unroutable.
/// </summary>
public static class RabbitMqTopology
{
    /// <summary>Declares <paramref name="exchange" /> and, for a work exchange, its durable queue and binding.</summary>
    public static async Task DeclareAsync(IChannel channel, string exchange, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, true, false, cancellationToken: ct);

        var queue = WorkQueueFor(exchange);
        if (queue is null) return;

        await channel.QueueDeclareAsync(queue, true, false, false, cancellationToken: ct);
        await channel.QueueBindAsync(queue, exchange, string.Empty, cancellationToken: ct);
    }

    /// <summary>The durable work queue bound to <paramref name="exchange" />, or null for a broadcast exchange.</summary>
    public static string? WorkQueueFor(string exchange) => exchange switch
    {
        RabbitMqSettings.ExchangeName => RabbitMqSettings.QueueName,
        RabbitMqSettings.AlertsExchangeName => RabbitMqSettings.AlertsQueueName,
        _ => null
    };
}
