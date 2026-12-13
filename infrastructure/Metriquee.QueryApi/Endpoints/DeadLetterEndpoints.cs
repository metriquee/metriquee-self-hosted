using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.Shared.Services;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     Messages the worker could not process (after the broker's delivery limit) wait in dead-letter queues.
///     Admins see the counts and send them back for processing once the cause is fixed.
/// </summary>
internal static class DeadLetterEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var group = api.MapGroup("/system/dead-letters").RequireRole(OperatorRoles.Admin);

        group.MapGet("/", async Task<IResult> (DeadLetterQueues queues, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await queues.ListAsync(ct));
            }
            catch (BrokerUnavailableException ex)
            {
                return BrokerUnavailable(ex);
            }
        });

        group.MapPost("/{queue}/requeue", async Task<IResult> (string queue, DeadLetterQueues queues,
            CancellationToken ct) =>
        {
            try
            {
                return await queues.RequeueAsync(queue, ct) is { } moved
                    ? Results.Ok(new { requeued = moved })
                    : ApiResults.NotFound($"No dead-letter queue '{queue}'.");
            }
            catch (BrokerUnavailableException ex)
            {
                return BrokerUnavailable(ex);
            }
        });
    }

    private static IResult BrokerUnavailable(BrokerUnavailableException ex) =>
        Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "RabbitMQ is not available");
}
