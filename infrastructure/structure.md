# Metriquee — Project Structure

How the repository is organized, how the projects depend on each other, and how the containers fit
together at runtime. For behavior see [`README.md`](README.md) and [`apis.md`](apis.md).

---

## Repository layout

```
Infrastructure/
├─ Metriquee.sln
├─ docker-compose.yml            # full stack: pipeline + storage + proxies (prebuilt GHCR images)
├─ docker-compose.dev.yml        # dev/admin overlay (Kibana, mongo-express, NPM, nginx)
├─ docker-compose.build.yml      # build overlay: local source builds instead of published images
├─ global.json                   # pins .NET SDK 9
├─ nginx/default.conf            # reverse proxy → ingest-api
├─ README.md · apis.md · structure.md
├─ docs/query-api-design.md      # query API design doc
│
├─ Metriquee.Shared/                         # cross-service library
│  ├─ Apps/                                   # shared app registry (ingest api, worker, query api)
│  │  ├─ AppId.cs                             # AppId (fixed GUID) + ingest key generate/hash
│  │  ├─ RegisteredAppDocument.cs             # Mongo app_registry write model
│  │  ├─ RegisteredAppStore.cs                # register/validate keys (cached)
│  │  ├─ RegisteredAppRefreshService.cs       # load at startup + 5-min fallback reload (IHostedService)
│  │  └─ AppRegistryChangeListener.cs         # reloads the cache on app-registry events (ingest, worker)
│  ├─ Configuration/RabbitMqSettings.cs      # section + exchange/queue names + retry knobs
│  ├─ Contracts/BatchLogReceived.cs          # BatchLogReceived + Http/Exception/Metrics/Health DTOs
│  ├─ Contracts/AppRegistryChanged.cs        # app/key change event (query API → app-registry exchange)
│  ├─ Extensions/RabbitMqExtensions.cs       # connection (retrying) + publisher DI
│  ├─ Extensions/AppRegistryExtensions.cs    # AddAppRegistry / AddAppRegistryChangeListener DI
│  └─ Services/RabbitMqPublisher.cs          # gated single-channel publisher (IRabbitMqPublisher)
│
├─ Metriquee.IngestApi/                      # ingestion API (thin/fast)
│  ├─ Auth/IngestKeyMiddleware.cs            # X-Api-Key check before the body is read
│  ├─ Endpoints/LogsEndpoints.cs             # POST /api/logs, /api/logs/console, GET /api/logs/config
│  ├─ Endpoints/OtlpEndpoints.cs             # POST /v1/traces (OTLP/HTTP, protobuf or JSON)
│  ├─ Otlp/                                  # OTLP trace decoder (no generated code)
│  ├─ Models/BatchPayload.cs                 # wire payload
│  └─ Program.cs · appsettings.json · Dockerfile
│
├─ Metriquee.WorkerService/                  # async persistence
│  ├─ Consumers/BatchLogConsumerService.cs   # BackgroundService: consume, ack / nack (broker dead-letters)
│  ├─ Consumers/BatchLogReceivedConsumer.cs  # map + persist to Mongo (incl. http_bodies) / ES
│  ├─ Documents/*Document.cs                  # Mongo write models + LogSearchDocument (ES)
│  ├─ Configuration/*Settings.cs              # Mongo / ElasticSearch
│  ├─ Extensions/*Extensions.cs              # DI + serializer
│  └─ Program.cs · appsettings.json · Dockerfile
│
├─ Metriquee.QueryApi/                        # operator read API (dashboard)
│  ├─ Apps/AppRegistry.cs                     # appId ↔ apiKey/name (from the shared app_registry)
│  ├─ Apps/AppRegistryEvents.cs               # publishes AppRegistryChanged on app create/delete
│  ├─ Auth/OperatorAuthFilter.cs              # constant-time bearer token
│  ├─ Common/                                 # Cursor, TimeRange, StatusFilter, Paged, Pager, ApiResults
│  ├─ Configuration/                          # Mongo/Operator/QueryLimits settings
│  ├─ Endpoints/                              # QueryEndpoints, SelfHealthEndpoints, EndpointHelpers
│  ├─ Mcp/                                    # MCP server: tools, access, settings, OAuth store, limits
│  ├─ Models/Responses.cs                     # response DTOs (McpModels.cs: the MCP ones)
│  ├─ Reads/                                  # Agg + App/Http/Exception/Metrics/Health reads
│  ├─ Storage/                                # MongoModule, MongoCollections, IndexInitializer, ReadModels, BodyStore
│  └─ Program.cs · appsettings.json · Dockerfile · README.md
│
├─ Metriquee.QueryApi.Tests/                  # xUnit
   ├─ UnitTests.cs                            # parsing/cursor/appId (no Docker)
   ├─ IntegrationFixtures.cs                  # Mongo Testcontainer + WebApplicationFactory
   ├─ McpTests.cs                             # MCP: OAuth, tools, scopes, limits, off by default
   └─ QueryApiTests.cs                        # auth, aggregation, trace, http list (skip w/o Docker)
├─ Metriquee.IngestApi.Tests/                 # real MongoDB + RabbitMQ: keys, limits, gzip, 503, log config
└─ Metriquee.WorkerService.Tests/             # real MongoDB, RabbitMQ, Elasticsearch: storage, jobs, search
```

---

## Project dependencies

```mermaid
graph TD
    Shared["Metriquee.Shared<br/>contracts + RabbitMQ"]
    Ingest["Metriquee.IngestApi"]
    Worker["Metriquee.WorkerService"]
    Query["Metriquee.QueryApi"]
    Tests["Metriquee.QueryApi.Tests"]

    Ingest --> Shared
    Worker --> Shared
    Tests --> Query

    note["QueryApi is standalone — it defines its own<br/>read models to stay decoupled from the worker"]
    Query -.-> note
```

The **write side** (ingest API + worker) shares contracts via `Metriquee.Shared`. The **read side**
(`QueryApi`) deliberately keeps its own read models so the two evolve independently; the only coupling
is the BSON field names and the `DateTimeOffset` serializer representation, which both sides register
identically.

---

## Runtime / deployment topology

```mermaid
graph TD
    Agent["agent"] -->|":8380/ingest"| nginx["dashboard nginx :8380"]
    Browser["operator browser"] -->|":8380/ and /api"| nginx
    nginx -->|/ingest| ingest["ingest-api :8080"]
    nginx -->|"/api, /mcp, /oauth"| query["query-api :8080"]

    ingest -->|publish| rabbitmq[("rabbitmq")]
    rabbitmq --> worker["worker-service"]
    worker --> mongo[("mongo")]
    worker --> elasticsearch[("elasticsearch")]
    query --> mongo

    kibana["kibana"] --> elasticsearch

    classDef ext fill:#eef,stroke:#557;
    class Agent,Dashboard ext;
```

### Compose start-up dependencies (`depends_on`)

```mermaid
graph TD
    esinit["elasticsearch-init"] -.->|service_healthy| elasticsearch
    kibana -.->|healthy + init done| elasticsearch
    ingest["ingest-api"] -.->|service_healthy| rabbitmq
    nginx -.->|service_healthy| ingest
    query["query-api"] -.->|healthy| mongo
    worker["worker-service"] -.->|healthy| rabbitmq
    worker -.->|healthy| mongo
    worker -.->|healthy| elasticsearch
```

Health gates ensure ordering: backing stores become healthy, init jobs (ES users) run
to completion, then the app services start.

---

## Query API — internal layering

```mermaid
flowchart TD
    REQ["GET /api/apps/{appId}/..."] --> AUTH["OperatorAuthFilter<br/>(bearer, constant-time)"]
    AUTH --> EP["Endpoints (QueryEndpoints)"]
    EP --> H["EndpointHelpers<br/>resolve app · range · limit"]
    H --> REG["AppRegistry<br/>appId → apiKey"]
    EP --> READS["Reads<br/>App / Http / Exception / Metrics / Health + Agg"]
    READS --> COLL["MongoCollections<br/>typed read models"]
    READS --> BODY["BodyStore"]
    COLL --> MONGO[("MongoDB")]
    BODY -->|"http_bodies"| MONGO
    IDX["MongoIndexInitializer<br/>(IHostedService, startup)"] --> MONGO
    ERR["503 middleware<br/>(MongoException → retryable)"] -.-> EP
```

Aggregations (overview, endpoints, metrics series, exception groups) are built as raw Mongo pipelines
in `Reads/Agg.cs` (`$percentile`, `$dateTrunc`, status-class `$sum`). Lists use keyset cursors; the
exception-group list uses an offset cursor.

---

## Worker — internal flow

```mermaid
flowchart TD
    Q[("RabbitMQ quorum queue<br/>batch-logs")] --> CONS["BatchLogConsumerService<br/>(BackgroundService, prefetch 1)"]
    Q -.->|"after 5 failed deliveries"| DLQ[("batch-logs.dlq")]
    CONS -->|"deserialize, ack / nack"| PROC["BatchLogReceivedConsumer.ProcessAsync"]
    PROC --> PH["ProcessHttpEvents"]
    PH --> MONGO[("Mongo http_events + http_bodies")]
    PROC --> PX["ProcessExceptionEvents"] --> MONGO
    PROC --> PM["ProcessMetricsEvents"] --> MONGO
    PROC --> PHe["ProcessHealthEvents"] --> MONGO
    PROC --> ES[("Elasticsearch log-events")]
```

The consumer declares the topology (exchange, quorum queue, dead-letter queue) and acks manually. A
batch that fails goes back to the queue; the broker counts deliveries and after 5 moves it to
`batch-logs.dlq`, where admins see the count under **Settings → Failed messages** and can send the
messages back once the cause is fixed. An unparseable message goes to the DLQ at once. `ProcessHealthEvents` normalizes `JsonElement` health `data` to CLR types before insert.

---

## Conventions worth knowing

- **.NET 10**, minimal APIs, `Microsoft.NET.Sdk.Web` (ingest/query) / `.Worker` (worker).
- **BSON field names are PascalCase** (no camelCase convention registered); `DateTimeOffset` is stored
  as a native BSON UTC date on both write and read sides.
- **RabbitMQ**: durable fanout exchange `batch-log-received` feeding the quorum queue `batch-logs`
  (dead-letter queue `batch-logs.dlq`), persistent messages stamped with a `MessageId`, published with
  confirms.
- **Config**: env-overridable; committed `appsettings.json` hold no credentials (they come from `.env`).
