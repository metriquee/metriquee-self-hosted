using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using Testcontainers.MongoDb;
using Xunit;

namespace Metriquee.QueryApi.Tests;

/// <summary>
///     Spins up one MongoDB 7 container shared by all integration tests in the collection. If Docker
///     is not available the fixture comes up with <see cref="Available" /> = false and the tests skip
///     (rather than fail), so the suite is green on machines without Docker while still running fully
///     where Docker is present.
/// </summary>
public sealed class MongoFixture : IAsyncLifetime
{
    private MongoDbContainer? _container;

    public bool Available { get; private set; }
    public string ConnectionString => _container!.GetConnectionString();

    public async Task InitializeAsync()
    {
        try
        {
            _container = new MongoDbBuilder().WithImage("mongo:7.0").Build();
            await _container.StartAsync();

            // Match the read/write representation used by the worker and query API so seeded
            // DateTimeOffset values are stored as native BSON dates (queryable by range / $dateTrunc).
            BsonSerializer.TryRegisterSerializer(new DateTimeOffsetSerializer(BsonType.DateTime));
            Available = true;
        }
        catch
        {
            Available = false;
        }
    }

    public Task DisposeAsync()
    {
        return _container?.DisposeAsync().AsTask() ?? Task.CompletedTask;
    }
}

[CollectionDefinition(Name)]
public sealed class MongoCollectionFixture : ICollectionFixture<MongoFixture>
{
    public const string Name = "mongo";
}

/// <summary>Test host pointed at the throwaway Mongo + app registry. Operators authenticate via the
///     email/password login flow (see QueryApiTests.RegisterOperatorAsync).</summary>
public sealed class QueryApiFactory(string connectionString, string database, bool allowRegistration = false)
    : WebApplicationFactory<Program>
{
    public const string IngestKey = "test-key";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mongo:ConnectionString"] = connectionString,
                ["Mongo:Database"] = database,
                ["OperatorAuth:AllowRegistration"] = allowRegistration ? "true" : "false",
                // Apps are no longer configured statically — the test registers IngestKey into the
                // shared app_registry (see QueryApiTests.RegisterTestAppAsync).
                // MinIO is not exercised by these tests (seeded events carry no body keys).
                ["MinIO:Endpoint"] = "localhost:9",
                ["MinIO:AccessKey"] = "x",
                ["MinIO:SecretKey"] = "y",
                ["MinIO:Bucket"] = "log-bodies",
                ["MinIO:Secure"] = "false"
            });
        });
    }
}