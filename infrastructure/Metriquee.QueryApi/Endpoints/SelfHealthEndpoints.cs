using Metriquee.QueryApi.Storage;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Endpoints;

public static class SelfHealthEndpoints
{
    public static WebApplication MapSelfHealthEndpoints(this WebApplication app)
    {
        // Liveness: the process is up. Unauthenticated.
        app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

        // Readiness: Mongo is reachable. Returns 503 so orchestrators hold traffic until storage is up.
        app.MapGet("/readyz", async (MongoCollections collections, CancellationToken ct) =>
        {
            try
            {
                await collections.Database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1),
                    cancellationToken: ct);
                return Results.Ok(new { status = "ready" });
            }
            catch (Exception ex) when (ex is MongoException or TimeoutException)
            {
                return Results.Problem("Mongo is not reachable.",
                    statusCode: StatusCodes.Status503ServiceUnavailable, title: "Not Ready");
            }
        });

        return app;
    }
}