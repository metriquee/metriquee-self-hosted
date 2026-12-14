using Metriquee.Shared.Apps;
using Metriquee.Shared.Retention;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using Testcontainers.MongoDb;
using Testcontainers.RabbitMq;

namespace Metriquee.IngestApi.Tests;

/// <summary>A real MongoDB (app registry) and RabbitMQ for the ingest API, shared by the tests.</summary>
public sealed class IngestFixture : IAsyncLifetime
{
    public const string RabbitUser = "metriquee";
    public const string RabbitPassword = "metriquee-test";

    private MongoDbContainer? _mongo;
    private RabbitMqContainer? _rabbit;

    public bool Available { get; private set; }
    public string MongoConnectionString => _mongo!.GetConnectionString();
    public string RabbitHost => _rabbit!.Hostname;
    public int RabbitPort => _rabbit!.GetMappedPublicPort(5672);

    public async Task InitializeAsync()
    {
        try
        {
            _mongo = new MongoDbBuilder("mongo:8.3.13")
                // Starts on Linux 6.19+ kernels too (see the mongo service in docker-compose.yml).
                .WithEnvironment("GLIBC_TUNABLES", "glibc.pthread.rseq=1")
                .Build();
            _rabbit = new RabbitMqBuilder("rabbitmq:4.3.2-management")
                .WithUsername(RabbitUser).WithPassword(RabbitPassword).Build();
            await Task.WhenAll(_mongo.StartAsync(), _rabbit.StartAsync());
            Available = true;
        }
        catch
        {
            Available = false;
        }
    }

    public async Task DisposeAsync()
    {
        if (_mongo is not null) await _mongo.DisposeAsync();
        if (_rabbit is not null) await _rabbit.DisposeAsync();
    }

    public async Task<IConnection> ConnectRabbitAsync() =>
        await new ConnectionFactory
        {
            HostName = RabbitHost, Port = RabbitPort, UserName = RabbitUser, Password = RabbitPassword
        }.CreateConnectionAsync();
}

[CollectionDefinition(Name)]
public sealed class IngestCollection : ICollectionFixture<IngestFixture>
{
    public const string Name = "ingest";
}

/// <summary>The ingest API on a fresh database, against the fixture's RabbitMQ (or an unreachable one).</summary>
/// <remarks>Runs on Kestrel, not the in-memory test server: the 10 MB body limit is Kestrel's.</remarks>
public sealed class IngestFactory : WebApplicationFactory<Program>
{
    private readonly IngestFixture fixture;
    private readonly string database;
    private readonly int rateLimitPerSecond;
    private readonly bool brokerReachable;

    public IngestFactory(IngestFixture fixture, string database, int rateLimitPerSecond = 100,
        bool brokerReachable = true)
    {
        this.fixture = fixture;
        this.database = database;
        this.rateLimitPerSecond = rateLimitPerSecond;
        this.brokerReachable = brokerReachable;
        UseKestrel(0);
        StartServer();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mongo:ConnectionString"] = fixture.MongoConnectionString,
            ["Mongo:Database"] = database,
            ["RabbitMQ:Host"] = brokerReachable ? fixture.RabbitHost : "127.0.0.1",
            // Nothing listens on port 1: the broker is unreachable.
            ["RabbitMQ:Port"] = (brokerReachable ? fixture.RabbitPort : 1).ToString(),
            ["RabbitMQ:Username"] = IngestFixture.RabbitUser,
            ["RabbitMQ:Password"] = IngestFixture.RabbitPassword,
            ["RabbitMQ:RetryDelayMs"] = "100",
            ["Ingest:RateLimitPerSecond"] = rateLimitPerSecond.ToString()
        }));
    }

    public RegisteredAppStore Registry => Services.GetRequiredService<RegisteredAppStore>();

    /// <summary>Registers an app and returns its id and raw ingest key.</summary>
    public async Task<(string AppId, string Key)> RegisterAppAsync(string name = "orders-api")
    {
        var (app, key) = await Registry.RegisterAsync(name, "production", RetentionPolicy.Defaults, CancellationToken.None);
        return (app.AppId, key);
    }
}
