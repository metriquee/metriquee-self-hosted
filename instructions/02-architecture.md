# 02 — Architecture

Telemetry flows one way — apps → ingestion → storage → dashboard — with a fast, thin front door and
all the heavy work done asynchronously.

```mermaid
flowchart LR
    Agent["Instrumented apps<br/>(Metriquee.NetCore)"] -->|"X-Api-Key, :8380/ingest"| Nginx["nginx :8380<br/>(dashboard container)"]
    Operators["Operators (browser)"] -->|"session cookie, :8380/ and /api"| Nginx
    Nginx -->|"/ingest"| Ingest["Ingest API"]
    Nginx -->|"/api"| Query["Query API"]
    Ingest -->|"RabbitMQ"| Worker["Worker"]
    Worker --> Mongo[("MongoDB<br/>events + http_bodies")]
    Worker --> ES[("Elasticsearch")]
    Query --> Mongo
    Query --> ES
```

The ingest API is thin and fast (validate key → enqueue → `202`); persistence and indexing happen asynchronously in the worker. The Query API is **read-only**.

## Components

| Component | Project (`infrastructure/`) | Responsibility |
|---|---|---|
| **Ingest API** | `Metriquee.IngestApi` | Authenticates the ingest `X-Api-Key`, accepts batches, publishes to RabbitMQ. |
| **Worker Service** | `Metriquee.WorkerService` | Consumes batches; persists events to Mongo (bodies in `http_bodies`), indexes to Elasticsearch. |
| **Query API** | `Metriquee.QueryApi` | Operator-authenticated read API for the dashboard (Mongo aggregates and bodies, Elasticsearch full-text search). Announces app/key changes on the `app-registry` exchange so the ingest API's key cache updates at once. |
| **Shared** | `Metriquee.Shared` | Cross-service library: contracts, RabbitMQ publisher/connection, shared app registry. |

The **write side** (ingest API + worker) shares contracts via `Metriquee.Shared`. The **read side**
(`QueryApi`) deliberately keeps its own read models so the two evolve independently; the only coupling
is the BSON field names and the `DateTimeOffset` serializer representation, registered identically on
both sides.

## Worker — internal flow

```mermaid
flowchart TD
    Q[("RabbitMQ quorum queue<br/>batch-logs")] --> CONS["BatchLogConsumerService<br/>(BackgroundService, prefetch 1)"]
    Q -.->|"after 5 failed deliveries"| DLQ[("batch-logs.dlq")]
    CONS -->|"deserialize, ack / nack"| PROC["BatchLogReceivedConsumer.ProcessAsync"]
    PROC --> PH["ProcessHttpEvents"] --> MONGO[("Mongo http_events + http_bodies")]
    PROC --> PX["ProcessExceptionEvents"] --> MONGO
    PROC --> PM["ProcessMetricsEvents"] --> MONGO
    PROC --> PHe["ProcessHealthEvents"] --> MONGO
    PROC --> ES[("Elasticsearch log-events")]
```

The consumer declares the topology (exchange, quorum queue, dead-letter queue) and acks manually. A
batch that fails goes back to the queue; the broker counts deliveries and after 5 moves it to
`batch-logs.dlq`, where admins see the count under **Settings → Failed messages** and can send the
messages back once the cause is fixed. An unparseable message goes to the DLQ at once.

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
