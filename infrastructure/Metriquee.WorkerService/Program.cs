using Metriquee.Shared.Extensions;
using Metriquee.WorkerService.Alerting;
using Metriquee.WorkerService.Configuration;
using Metriquee.WorkerService.Consumers;
using Metriquee.WorkerService.Diagnostics;
using Metriquee.WorkerService.Extensions;
using Metriquee.WorkerService.Search;

var builder = Host.CreateApplicationBuilder(args);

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

builder.Services.AddSingleton<WorkerStats>();
builder.Services.AddScoped<BatchLogReceivedConsumer>();
// Ensure the search index template exists before the consumer begins indexing.
builder.Services.AddHostedService<ElasticIndexInitializer>();
builder.Services.AddHostedService<BatchLogConsumerService>();

// Threshold rule evaluation + alert delivery.
builder.Services.AddHostedService<AlertEvaluatorService>();
builder.Services.AddHostedService<AlertDeliveryConsumer>();

var host = builder.Build();
host.Run();