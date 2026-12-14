using Metriquee.Shared.Diagnostics;
using Metriquee.Shared.Extensions;
using Metriquee.Shared.Hosting;
using Metriquee.Shared.Logging;
using Metriquee.WorkerService.Alerting;
using Metriquee.WorkerService.Configuration;
using Metriquee.WorkerService.Consumers;
using Metriquee.WorkerService.Diagnostics;
using Metriquee.WorkerService.Extensions;
using Metriquee.WorkerService.Jobs;
using Metriquee.WorkerService.Search;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Driver;

if (HealthcheckCommand.TryRun(args, HealthEndpoints.LivePath) is { } healthcheckExitCode) return healthcheckExitCode;

// A web host only for /health/live and /health/ready on the internal port 8080; the work itself is done by
// the hosted services below.
var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformLogging("worker-service");
builder.AddPlatformMetrics("metriquee-worker", WorkerStats.MeterName);

builder.Services.AddMongo(builder.Configuration);
builder.Services.AddRabbitMq(builder.Configuration);
builder.Services.AddElasticSearch(builder.Configuration);

// Alerting (M5): the app registry (resolves appId ↔ ingest key for evaluation + names), the shared alerting
// domain (channel/rule/state/history stores, providers, dispatcher), and the worker-side detection/delivery.
builder.Services.AddAppRegistry(builder.Configuration);
builder.Services.AddAppRegistryChangeListener();
builder.Services.AddAlerting(builder.Configuration);
builder.Services.Configure<AlertingWorkerSettings>(builder.Configuration.GetSection(AlertingWorkerSettings.SectionName));
builder.Services.AddSingleton<IAlertPublisher, AlertPublisher>();
builder.Services.AddSingleton<AlertSink>();
builder.Services.AddSingleton<AlertDetector>();

builder.Services.Configure<WorkerSettings>(builder.Configuration.GetSection(WorkerSettings.SectionName));
builder.Services.AddSingleton<WorkerStats>();
builder.Services.AddSingleton<IServiceActivity>(sp => sp.GetRequiredService<WorkerStats>());
builder.Services.AddHostedService<QueueDepthSampler>();
builder.Services.Configure<HostSettings>(builder.Configuration.GetSection(HostSettings.SectionName));
builder.Services.AddHostedService<HostSampler>();
builder.Services.AddScoped<BatchLogReceivedConsumer>();
// Ensure the search index template exists before the consumer begins indexing.
builder.Services.AddHostedService<ElasticIndexInitializer>();
builder.Services.AddSingleton<BatchLogConsumerService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<BatchLogConsumerService>());

// Background jobs the query API queues (retention changes, app deletion), and search maintenance.
builder.Services.AddSingleton<SearchMaintenance>();
builder.Services.AddSingleton<IJobHandler, RetentionApplyJob>();
builder.Services.AddSingleton<IJobHandler, AppDeleteJob>();
builder.Services.AddSingleton<JobRunnerService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<JobRunnerService>());
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddHostedService<SearchRetentionService>();

// Threshold rule evaluation + alert delivery.
builder.Services.AddHostedService<AlertEvaluatorService>();
builder.Services.AddSingleton<Metriquee.Shared.Uptime.UptimeStore>();
builder.Services.AddSingleton<Metriquee.Shared.Slo.SloStore>();
builder.Services.AddSingleton<Metriquee.WorkerService.Uptime.IUptimeHttp, Metriquee.WorkerService.Uptime.UptimeHttp>();
builder.Services.AddSingleton<Metriquee.WorkerService.Uptime.UptimeCheckService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Metriquee.WorkerService.Uptime.UptimeCheckService>());
// Alerts on Metriquee itself (platform rules) from the Query API's System status.
builder.Services.Configure<PlatformMonitorSettings>(builder.Configuration.GetSection(PlatformMonitorSettings.SectionName));
builder.Services.AddHttpClient(PlatformAlertMonitor.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHostedService<PlatformAlertMonitor>();
builder.Services.AddSingleton<AlertDeliveryConsumer>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AlertDeliveryConsumer>());

// Ready: RabbitMQ (added by AddRabbitMq), MongoDB, Elasticsearch, both consumers, and whether Elasticsearch
// rejected documents since the start (degraded, not failing).
builder.Services.AddHealthChecks()
    .Add(new HealthCheckRegistration("mongo",
        sp => new MongoHealthCheck(() => sp.GetRequiredService<IMongoDatabase>()), null, null))
    .AddCheck<ElasticsearchHealthCheck>("elasticsearch")
    .AddCheck<ConsumerHealthCheck<BatchLogConsumerService>>("batch-consumer")
    .AddCheck<ConsumerHealthCheck<AlertDeliveryConsumer>>("alert-consumer")
    .AddCheck<SearchRejectionsHealthCheck>("search-rejections");

var app = builder.Build();
app.MapMetriqueeHealth();
app.MapPlatformMetrics();
app.Run();
return 0;

// Visible to the integration tests (WebApplicationFactory<Program>).
public partial class Program;
