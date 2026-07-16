# 02 — Architecture

Telemetry flows one way — apps → ingestion → storage → dashboard — with a fast, thin front door and
all the heavy work done asynchronously.

```mermaid
flowchart LR
    Agent["Instrumented apps<br/>(Metriquee.NetCore)"] -->|"X-Api-Key"| Collector["Collector :8080"]
    Collector -->|"RabbitMQ"| Worker["Worker"]
    Worker --> Mongo[("MongoDB")]
    Worker --> MinIO[("MinIO bodies")]
    Worker --> ES[("Elasticsearch")]
    Dashboard["Dashboard / operators"] -->|"Bearer session"| Query["Query API :5001"]
    Query --> Mongo
    Query --> MinIO
    Query --> ES
```

The collector is thin and fast (validate key → enqueue → `202`); persistence, body offload, and
indexing happen asynchronously in the worker. The Query API is **read-only**.

## Components

| Component | Project (`infrastructure/`) | Responsibility |
|---|---|---|
| **Collector API** | `Metriquee.CollectorApi` | Authenticates the ingest `X-Api-Key`, accepts batches, publishes to RabbitMQ. |
| **Worker Service** | `Metriquee.WorkerService` | Consumes batches; persists to Mongo, offloads bodies to MinIO, indexes to Elasticsearch. |
| **Query API** | `Metriquee.QueryApi` | Operator-authenticated read API for the dashboard (Mongo aggregates, MinIO bodies, Elasticsearch full-text search). |
| **Shared** | `Metriquee.Shared` | Cross-service library: contracts, RabbitMQ publisher/connection, shared app registry. |

The **write side** (collector + worker) shares contracts via `Metriquee.Shared`. The **read side**
(`QueryApi`) deliberately keeps its own read models so the two evolve independently; the only coupling
is the BSON field names and the `DateTimeOffset` serializer representation, registered identically on
both sides.

## Worker — internal flow

```mermaid
flowchart TD
    Q[("RabbitMQ queue<br/>batch-log-received")] --> CONS["BatchLogConsumerService<br/>(BackgroundService, prefetch 1)"]
    CONS -->|"deserialize + retry/poison policy"| PROC["BatchLogReceivedConsumer.ProcessAsync"]
    PROC --> PH["ProcessHttpEvents"] --> MINIO[("MinIO bodies")]
    PH --> MONGO[("Mongo http_events")]
    PROC --> PX["ProcessExceptionEvents"] --> MONGO
    PROC --> PM["ProcessMetricsEvents"] --> MONGO
    PROC --> PHe["ProcessHealthEvents"] --> MONGO
    PROC --> ES[("Elasticsearch log-events")]
```

The consumer holds its own channel, declares the durable exchange/queue/binding, and acks manually so
the retry-then-drop policy controls redelivery.

## Alerting (evaluation + delivery, in the worker)

Detection and delivery are decoupled by a durable `alerts` queue so ingestion stays fast and delivery
gets independent retry:

- **Inline detection** runs as each batch is processed: `new-exception-issue`, `exception-regression`,
  `health-degraded`.
- **`AlertEvaluatorService`** sweeps window/threshold rules on a timer
  (`Alerting:EvaluationIntervalSeconds`, default 60s): `error-rate`, `latency-p95`, `cpu`, `memory`,
  `no-data`. A global (`*`) rule fans out over every registered app.
- **Cooldown + recovery** are tracked in `alert_state`; threshold rules send a one-shot back-to-normal.
- **`AlertDeliveryConsumer`** drains `alerts`, fans out via the providers, and records each outcome in
  `alert_history`.

Full detail: [`../infrastructure/README.md`](../infrastructure/README.md) and
[`../infrastructure/structure.md`](../infrastructure/structure.md).
