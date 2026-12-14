using System.Collections.Concurrent;
using Metriquee.Shared.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using Testcontainers.MongoDb;
using Xunit;

namespace Metriquee.QueryApi.Tests;

/// <summary>
///     Spins up one MongoDB 8 container shared by all integration tests in the collection. If Docker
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
            _container = new MongoDbBuilder("mongo:8.3.13")
                // Starts on Linux 6.19+ kernels too (see the mongo service in docker-compose.yml).
                .WithEnvironment("GLIBC_TUNABLES", "glibc.pthread.rseq=1")
                .Build();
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
public sealed class QueryApiFactory(string connectionString, string database, bool allowRegistration = false,
    Action<IServiceCollection>? configureServices = null)
    : WebApplicationFactory<Program>
{
    public const string IngestKey = "mq_test_0123456789abcdef0123456789abcdef01234567";
    public const string TestAppId = "0193b4c2a1f07c3d9e8f00112233aabb";

    /// <summary>Messages the API published (no RabbitMQ in tests).</summary>
    public RecordingPublisher Published { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mongo:ConnectionString"] = connectionString,
                ["Mongo:Database"] = database,
                ["Secrets:EncryptionKey"] = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff",
                ["OperatorAuth:AllowRegistration"] = allowRegistration ? "true" : "false",
                // Apps are no longer configured statically — the test registers IngestKey into the
                // shared app_registry (see QueryApiTests.RegisterTestAppAsync).
            });
        });
        builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IRabbitMqPublisher>(Published));
            configureServices?.Invoke(services);
        });
    }
}

/// <summary>Stands in for RabbitMQ: records every publish with its exchange.</summary>
public sealed class RecordingPublisher : IRabbitMqPublisher
{
    public ConcurrentQueue<(string Exchange, object Message)> Messages { get; } = new();

    public Task PublishAsync<T>(T message, CancellationToken ct = default)
    {
        return PublishToAsync("batch-log-received", message, ct);
    }

    public Task PublishToAsync<T>(string exchange, T message, CancellationToken ct = default)
    {
        Messages.Enqueue((exchange, message!));
        return Task.CompletedTask;
    }
}