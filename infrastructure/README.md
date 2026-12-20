# Metriquee — Self-Hosted Telemetry Platform

The **server side** of the `Metriquee.NetCore` agent: it ingests batched telemetry (HTTP requests,
exceptions, logs, runtime metrics, health) and OpenTelemetry spans from instrumented apps, persists it, and serves it to a
dashboard. This repo is the self-host infrastructure — an ingestion pipeline plus a query API, wired
together with `docker compose`.

---

## What it already does (implemented today)

| Area | Capability |
|---|---|
| **Request monitoring** | Per-request path / method / status / duration, request & response body capture (with header + JSON field masking), endpoint aggregation, overview KPIs. |
| **Error tracking** | Exception capture, grouped by type and the app's own stack frames, plus a full issue workflow — assign, resolve, ignore, comments, and **regression detection** (a resolved issue that occurs again becomes *regressed*). |
| **Logs** | The app's `ILogger` entries, filterable and exportable; per-category log levels set from the dashboard reach the app without a restart. |
| **Metrics** | Runtime metrics: CPU, working set, managed heap, GC gen0/1/2 counts, thread-pool stats, requests/sec. |
| **Health** | Pluggable custom health checks (`IMetriqueeChecker`) with a worst-of rollup status per app. |
| **Uptime & SLOs** | Per-app URL checks run by the worker (status, keyword, latency, TLS expiry) and SLOs over the app's own requests with an error budget and a fast-burn alert. |
| **Search** | Elasticsearch full-text + filtered search over log events, with highlights. |
| **Tracing** | OpenTelemetry spans over OTLP (`/ingest/v1/traces`), shown as a waterfall with the HTTP events and exceptions of the same `traceId`. |
| **Tagging** | `environment` / `release` / `host` carried end-to-end and filterable across every view. |
| **Alerting** | Telegram + generic webhook channels, threshold and event-driven rules, cooldown, recovery notifications, history, and per-channel test send. |
| **Multi-app** | App registry with per-app ingest keys and ready-to-paste connection strings. |
| **Platform** | Users with roles, email/password or OpenID Connect sign-in, API tokens, audit log, System status and System logs, per-app retention, backup/restore scripts, self-hosted `docker compose` stack with a guided installer. |

---

## Architecture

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

The ingest API is thin and fast (validate key → enqueue → `202`); persistence, body offload and
indexing happen asynchronously in the worker. The query API never writes telemetry; it reads it and
keeps the settings operators change.

| Component | Project | Responsibility |
|---|---|---|
| **Ingest API** | `Metriquee.IngestApi` | Authenticates the ingest `X-Api-Key`, accepts batches, publishes to RabbitMQ. |
| **Worker Service** | `Metriquee.WorkerService` | Consumes batches; persists events to Mongo (bodies in `http_bodies`), indexes to Elasticsearch. |
| **Query API** | `Metriquee.QueryApi` | Operator-authenticated API for the dashboard (Mongo aggregates and bodies, Elasticsearch full-text search, users, settings, audit log). |

---

## Quick start

The three .NET services and the dashboard run from prebuilt multi-arch images on GHCR
(`ghcr.io/metriquee/{ingest-api,worker-service,query-api,dashboard}`), pinned by `METRIQUEE_VERSION`
in `.env`. A deployment host needs Docker and nothing else.

### Guided installer (recommended)

The installer checks for Docker, downloads the compose files of its release (newest, or the one
`METRIQUEE_VERSION` names), asks a few questions (production vs development, credentials, ports), writes a `.env`, pulls the
images, and starts the stack.

**Linux / macOS**
```bash
curl -fsSL https://github.com/metriquee/metriquee-self-hosted/releases/latest/download/install.sh | bash
```

**Windows (PowerShell)**
```powershell
irm https://github.com/metriquee/metriquee-self-hosted/releases/latest/download/install.ps1 | iex
```

Set `METRIQUEE_VERSION` to pin a release, `METRIQUEE_DIR` to choose the install directory, or
`METRIQUEE_BUILD=1` to build from source instead of pulling.

### Manual

```bash
cp .env.example .env   # set METRIQUEE_VERSION and every *_PASSWORD (no defaults)
docker compose up -d   # production (core services only)
```

### Upgrade / rollback

```bash
# edit METRIQUEE_VERSION in .env, then:
docker compose pull && docker compose up -d
```

### Build from source

Only when you're changing the code — this replaces the published images with local builds tagged
`metriquee-local/*:dev`:

```bash
docker compose -f docker-compose.yml -f docker-compose.build.yml up -d --build
```

Open the dashboard at **http://localhost:8380**, create the first operator account (it becomes the superadmin; registration then closes), and click **Register
app** to get a connection string — paste it into your app's `Metriquee:Sender:ConnectionString` (see
the [.NET SDK](https://github.com/metriquee/metriquee-netcore#readme)).

### Production vs development

The stack is split into two compose files so production users only run the core platform:

| File | Contents |
|---|---|
| `docker-compose.yml` | **Production** — Elasticsearch, RabbitMQ, MongoDB, ingest/worker/query APIs, dashboard. |
| `docker-compose.dev.yml` | **Dev/admin tools** overlay — direct API and storage ports, Kibana, mongo-express, Nginx Proxy Manager (data-inspection / ops UIs not needed in production). |
| `docker-compose.build.yml` | **Build overlay** — swaps the published images for local source builds. |

One port is published: `METRIQUEE_PORT` (default `8380`). The dashboard container's nginx serves the
dashboard at `/`, the Query API at `/api` and the ingest API at `/ingest`; apps' connection strings
point at `http(s)://<host>:8380/ingest`. It is plain HTTP: for HTTPS put your own reverse proxy in
front (Caddy, nginx, Traefik; see [instructions/05-deployment.md](../instructions/05-deployment.md)).

```bash
# Production
docker compose up -d

# Development (core + admin tools)
docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d
```

All credentials and host ports live in `.env` (see [`.env.example`](.env.example)). **There are no
default passwords:** compose refuses to start while any `*_PASSWORD` is empty. The installers generate
them; for local development run `./dev-env.sh` (or `.\dev-env.ps1`), which writes a `.env` with random
passwords.

Local dev without containers:

```bash
dotnet build Metriquee.sln -c Release
dotnet test  Metriquee.sln              # integration tests (Testcontainers) skip if Docker is absent
dotnet run   --project Metriquee.IngestApi
dotnet run   --project Metriquee.QueryApi
```

---

## Ports (compose defaults)

| URL | Service | Stack |
|---|---|---|
| http://localhost:8380 | Dashboard (`/`), Query API (`/api`), ingest API (`/ingest`) | production |
| http://localhost:5000 | Ingest API, direct | **dev only** |
| http://localhost:5001 | Query API, direct | **dev only** |
| http://localhost:15672 | RabbitMQ (`RABBITMQ_USER` / `RABBITMQ_PASSWORD`) | **dev only** |
| localhost:27017 / :9200 / :5672 | MongoDB / Elasticsearch / AMQP | **dev only** |
| http://localhost:5601 | Kibana (`elastic` / `ELASTIC_PASSWORD`) | **dev only** |
| http://localhost:8081 | mongo-express (`MONGO_EXPRESS_USER` / `MONGO_EXPRESS_PASSWORD`) | **dev only** |
| http://localhost:81 | Nginx Proxy Manager (`admin@example.com` / `changeme`) | **dev only** |

Logins come from `.env`. In production only `METRIQUEE_PORT` is published; the APIs and the storage
services (MongoDB, Elasticsearch, RabbitMQ) are reachable only on the internal Docker network.

---

## Authentication

Two independent credentials by design:

- **Ingestion** → `X-Api-Key` (the app's ingest key), created via **Register app** and stored in the
  Mongo `app_registry`. No keys in config. The ingest API keeps every key in memory: it loads them at
  startup, and the query API announces each app create/delete on the RabbitMQ `app-registry` exchange,
  so a new key works and a deleted one stops working at once (a full reload every 5 minutes covers a
  missed event).
- **Query / dashboard** → the httpOnly `mq_session` cookie. Operators register / sign in with
  email + password; accounts live in Mongo (passwords PBKDF2-hashed). No auth secrets in config.
  Only the first account can self-register (it becomes the superadmin); registration then closes
  unless `OperatorAuth__AllowRegistration=true`.

Apps are addressed by a fixed, non-secret `appId` (a GUID given at registration); keys are stored
hashed and a raw key never appears in query URLs.

---

## Configuration

Everything is environment-overridable (`Section__Key` / `Section__Key__0`). The committed
`appsettings.json` files carry no credentials — compose passes them in from `.env`.

| Setting | Where | Dev default |
|---|---|---|
| `OperatorAuth:IdleTimeoutHours` / `OperatorAuth:MaxLifetimeHours` | Query API | `24` / `168` (session ends after 24h idle, 7 days at most) |
| `Ingest:RateLimitPerSecond` (`INGEST_RATE_LIMIT_PER_SECOND`) | Ingest API | `100` requests/s per ingest key, then 429 + `Retry-After` |
| `RabbitMQ` / `Mongo` / `ElasticSearch` | Ingest API & Worker | container hostnames |
| `Mongo` / `ElasticSearch` | Query API | container hostnames (same cluster the worker writes) |

---

## Alerting

Operators configure **channels** (Telegram / generic webhook) and **rules** from the dashboard
(**Alerts**); both persist to Mongo (`alert_channels`, `alert_rules`). The notification layer is
pluggable — a new channel type is one `INotificationProvider` class + a DI registration in
`Metriquee.Shared/Alerting`. Use **Test** on a channel to verify a bot token / webhook before relying
on it.

- **Secrets** (Telegram `botToken`, webhook `secret`, webhook headers) are encrypted in Mongo with
  `SECRETS_ENCRYPTION_KEY` (AES-256-GCM). The API shows them masked (`••••` + last 4 characters);
  admins reveal them with **Show secrets**. Back the key up with the data: without it they cannot be read.
- **Webhooks** are signed `X-Metriquee-Signature: sha256=<hmac>` when a secret is set; only `http(s)`
  URLs are accepted. A hosted/SaaS deployment should add SSRF protection (block internal targets).

**Evaluation + delivery (in the worker).** Detection and delivery are decoupled by a durable `alerts`
queue so ingestion stays fast and delivery gets independent retry:

- **Inline detection** runs as each batch is processed (it already sees every event): `new-exception-issue`
  and `exception-regression` (from the issue upsert's transitions) and `health-degraded`.
- The **`AlertEvaluatorService`** sweeps window/threshold rules on a timer (`Alerting:EvaluationIntervalSeconds`,
  default 60s): `error-rate`, `latency-p95`, `cpu`, `memory`, `no-data`. A global (`*`) rule fans out over
  every registered app; each rule honours its `EnvironmentFilter`.
- **Cooldown + recovery** are tracked in `alert_state`: a rule won't re-notify within its `CooldownSeconds`,
  and threshold rules send a one-shot back-to-normal notification when they recover.
- The **`AlertDeliveryConsumer`** drains `alerts`, fans out via the providers, and records each fired/recovered
  alert and its per-channel outcome in `alert_history` (surfaced at `GET /apps/{appId}/alerts/history` and the
  dashboard's **Alert history** view).
