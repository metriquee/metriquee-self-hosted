using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Retention;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using RabbitMQ.Client;
using Testcontainers.MongoDb;
using Testcontainers.RabbitMq;

namespace Metriquee.WorkerService.Tests;

/// <summary>
///     Real MongoDB, RabbitMQ and Elasticsearch (security on) for the worker. The worker connects to
///     Elasticsearch as <c>metriquee_writer</c> with the role docker-compose.yml gives it, read from that
///     file, so a missing privilege fails here as it would in production.
/// </summary>
public sealed partial class WorkerFixture : IAsyncLifetime
{
    public const string RabbitUser = "metriquee";
    public const string RabbitPassword = "metriquee-test";
    public const string ElasticPassword = "elastic-test";
    public const string WriterPassword = "writer-test";

    private MongoDbContainer? _mongo;
    private RabbitMqContainer? _rabbit;
    private IContainer? _elastic;

    public bool Available { get; private set; }
    public string MongoConnectionString => _mongo!.GetConnectionString();
    public string RabbitHost => _rabbit!.Hostname;
    public int RabbitPort => _rabbit!.GetMappedPublicPort(5672);
    public string ElasticUrl => $"http://{_elastic!.Hostname}:{_elastic.GetMappedPublicPort(9200)}";

    /// <summary>Elasticsearch as the <c>elastic</c> superuser, for the tests' own checks.</summary>
    public HttpClient Elastic { get; private set; } = null!;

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
            _elastic = new ContainerBuilder("docker.elastic.co/elasticsearch/elasticsearch:9.5.7")
                .WithEnvironment("discovery.type", "single-node")
                .WithEnvironment("xpack.security.enabled", "true")
                .WithEnvironment("ELASTIC_PASSWORD", ElasticPassword)
                .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
                .WithPortBinding(9200, true)
                .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r
                    .ForPort(9200).ForPath("/_cluster/health?wait_for_status=yellow")
                    .WithBasicAuthentication("elastic", ElasticPassword)))
                .Build();
            await Task.WhenAll(_mongo.StartAsync(), _rabbit.StartAsync(), _elastic.StartAsync());

            Elastic = new HttpClient { BaseAddress = new Uri(ElasticUrl + "/") };
            Elastic.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"elastic:{ElasticPassword}")));
            await CreateWriterAsync();
            Available = true;
        }
        catch
        {
            Available = false;
        }
    }

    public async Task DisposeAsync()
    {
        Elastic?.Dispose();
        if (_mongo is not null) await _mongo.DisposeAsync();
        if (_rabbit is not null) await _rabbit.DisposeAsync();
        if (_elastic is not null) await _elastic.DisposeAsync();
    }

    public async Task<IConnection> ConnectRabbitAsync() =>
        await new ConnectionFactory
        {
            HostName = RabbitHost, Port = RabbitPort, UserName = RabbitUser, Password = RabbitPassword
        }.CreateConnectionAsync();

    /// <summary>The documents of the app in the search data stream, after a refresh.</summary>
    public async Task<List<JsonElement>> SearchDocsAsync(string appId)
    {
        await Elastic.PostAsync("log-events/_refresh", null);
        var query = JsonSerializer.Serialize(new { size = 1000, query = new { term = new { appId } } });
        using var response = await Elastic.PostAsync("log-events/_search?ignore_unavailable=true",
            new StringContent(query, Encoding.UTF8, "application/json"));
        // Before the first write there is no stream, and just after it its shard may not be ready yet.
        if (!response.IsSuccessStatusCode) return [];
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (!json.RootElement.TryGetProperty("hits", out var hits)) return [];
        return hits.GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("_source").Clone()).ToList();
    }

    public async Task<JsonElement> GetJsonAsync(string path)
    {
        using var response = await Elastic.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private async Task CreateWriterAsync()
    {
        var compose = await File.ReadAllTextAsync(ComposeFile());
        var role = RoleLine().Match(compose);
        if (!role.Success) throw new InvalidOperationException("No metriquee_writer role in docker-compose.yml.");
        await PutAsync("_security/role/metriquee_writer", role.Groups[1].Value);
        await PutAsync("_security/user/metriquee_writer",
            $$"""{"password":"{{WriterPassword}}","roles":["metriquee_writer"]}""");
    }

    private async Task PutAsync(string path, string body)
    {
        using var response = await Elastic.PutAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));
        response.EnsureSuccessStatusCode();
    }

    private static string ComposeFile()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "docker-compose.yml");
            if (File.Exists(file) && File.Exists(Path.Combine(dir.FullName, "Metriquee.sln"))) return file;
        }

        throw new FileNotFoundException("docker-compose.yml next to Metriquee.sln not found.");
    }

    [GeneratedRegex(@"put _security/role/metriquee_writer '(\{.*\})'")]
    private static partial Regex RoleLine();
}

[CollectionDefinition(Name)]
public sealed class WorkerCollection : ICollectionFixture<WorkerFixture>
{
    public const string Name = "worker";
}

/// <summary>The worker on a fresh database, with the alert evaluator off.</summary>
public sealed class WorkerFactory(WorkerFixture fixture, Action<IServiceCollection>? replaceServices = null)
    : WebApplicationFactory<Program>
{
    public string Database { get; } = "worker_" + Guid.NewGuid().ToString("N")[..12];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mongo:ConnectionString"] = fixture.MongoConnectionString,
            ["Mongo:Database"] = Database,
            ["RabbitMQ:Host"] = fixture.RabbitHost,
            ["RabbitMQ:Port"] = fixture.RabbitPort.ToString(),
            ["RabbitMQ:Username"] = WorkerFixture.RabbitUser,
            ["RabbitMQ:Password"] = WorkerFixture.RabbitPassword,
            ["RabbitMQ:RetryDelayMs"] = "100",
            ["ElasticSearch:Url"] = fixture.ElasticUrl,
            ["ElasticSearch:Username"] = "metriquee_writer",
            ["ElasticSearch:Password"] = WorkerFixture.WriterPassword,
            ["Secrets:EncryptionKey"] = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff",
            ["Alerting:EvaluatorEnabled"] = "false",
            ["Worker:Concurrency"] = "4"
        }));
        if (replaceServices is not null) builder.ConfigureTestServices(replaceServices);
    }

    public IMongoDatabase Db => Services.GetRequiredService<IMongoDatabase>();
    public RegisteredAppStore Registry => Services.GetRequiredService<RegisteredAppStore>();

    public IMongoCollection<BsonDocument> Raw(string collection) => Db.GetCollection<BsonDocument>(collection);

    public async Task<string> RegisterAppAsync(string name = "orders-api", RetentionPolicy? retention = null)
    {
        var (app, _) = await Registry.RegisterAsync(name, "production", retention ?? RetentionPolicy.Defaults,
            CancellationToken.None);
        return app.AppId;
    }

    /// <summary>Starts the worker's hosted services (consumers, job runner, index initializer).</summary>
    public void Start() => _ = Server;
}
