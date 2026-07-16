<div align="center">

<img src="docs/banner.svg" alt="Metriquee — self-hosted application telemetry you actually own." width="900">

Ship request, error, metric, and health data from your apps to a stack that runs entirely on your
own infrastructure — then explore it in a fast operator dashboard. No SaaS, no per-seat pricing, no
data leaving your network.

<img src="docs/screenshots/overview.png" alt="Metriquee dashboard — application overview" width="900">

</div>

---

## What is this?

**Metriquee** is a lightweight, self-hosted alternative to hosted APM/observability tools. Your apps
embed a small agent that batches telemetry and ships it to your Metriquee stack; the stack persists,
indexes, and serves it to a dashboard your team signs into.

It's for teams who want request monitoring, error tracking, runtime metrics, health, search, and
alerting — **without** sending production data to a third party or paying by the host.

This repository is the **monorepo** for the self-hosted platform: the dashboard (`front/`) and the
backend + deployment stack (`infrastructure/`), plus docs (`instructions/`).

## Highlights

- **Request monitoring** — path/method/status/latency per request, endpoint aggregation, overview KPIs, request/response body capture with field masking.
- **Error tracking** — exceptions captured, grouped, and run through an issue workflow (assign, resolve, snooze, comment) with **regression detection** when a fixed issue comes back in a new release.
- **Runtime metrics** — CPU, memory/working set, GC, thread-pool, requests/sec over time.
- **Health** — pluggable custom health checks rolled up per app.
- **Full-text search** — Elasticsearch-backed search across events with highlights.
- **Alerting** — Telegram + webhook channels, threshold and event rules, cooldown, recovery, history.
- **Tagging & tracing** — `environment` / `release` / `host` filters everywhere; correlate a request's HTTP event and its exceptions by `traceId`.
- **Truly self-hosted** — one `docker compose` stack with a guided installer; operator login; no data leaves your infra.

## A look around the dashboard

|  |  |
|---|---|
| **Requests** — every HTTP call with status, latency, and a detail drawer | **Exceptions** — grouped issues with counts, trends, and workflow |
| <img src="docs/screenshots/requests.png" alt="HTTP requests" width="430"> | <img src="docs/screenshots/exceptions.png" alt="Exceptions" width="430"> |
| **Endpoints** — per-endpoint throughput, error rate, and latency | **Runtime metrics** — CPU, memory, GC, and throughput over time |
| <img src="docs/screenshots/endpoints.png" alt="Endpoints" width="430"> | <img src="docs/screenshots/metrics.png" alt="Metrics" width="430"> |

## Quick start (≈5 minutes)

### Install script (simplest)

The guided installer checks for Docker, fetches the project, asks a few questions (production vs
development, credentials, ports), writes a `.env`, and starts the whole stack.

**Linux / macOS**

```bash
curl -fsSL https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/install.sh | bash
```

**Windows (PowerShell)**

```powershell
irm https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/install.ps1 | iex
```

### Manual (Docker Compose)

Already have the repo and prefer to drive Compose yourself? You need **Docker** with Compose:

```bash
cd infrastructure
cp .env.example .env            # dev defaults work out of the box; change passwords for real use
docker compose up -d --build    # builds + starts the full stack
```

### Then, either way

1. Open the dashboard at **http://localhost:3000** and **create an operator account** (email + password).
2. Click **Register app** → copy the **connection string** it gives you.
3. Paste it into your instrumented app's `Metriquee:Sender:ConnectionString` (see the
   [agent package](../Packages/metriquee-netcore/README.md)) and run your app.
4. Watch requests, errors, and metrics show up in the dashboard.

Full installer detail (flags, production vs dev, re-runs): [instructions/05-deployment.md](instructions/05-deployment.md).

Want hot-reload while working on the dashboard itself? `cd front && npm install && npm run dev`
(http://localhost:5173).

## How it works

Telemetry flows one way — thin/fast ingestion up front, all the heavy work done asynchronously:

```mermaid
flowchart LR
    Agent["Your apps<br/>(Metriquee agent)"] -->|"X-Api-Key"| Ingest["Ingest API"]
    Ingest -->|"RabbitMQ"| Worker["Worker"]
    Worker --> Mongo[("MongoDB")]
    Worker --> MinIO[("MinIO bodies")]
    Worker --> ES[("Elasticsearch")]
    Dashboard["Dashboard"] -->|"Bearer session"| Query["Query API"]
    Query --> Mongo & MinIO & ES
```

The ingest API just validates the key and enqueues (`202`); the worker persists, offloads bodies, and
indexes. The Query API is read-only. Full detail with diagrams:
[instructions/02-architecture.md](instructions/02-architecture.md).

## What's in this repo

| Path | What it is |
|---|---|
| [`front/`](front/) | React + TypeScript + Vite operator **dashboard** (SPA over the Query API). |
| [`infrastructure/`](infrastructure/) | .NET 9 **backend** — ingest API, worker, query API, shared library — plus the `docker compose` stack and installer. |
| [`instructions/`](instructions/) | Human- and AI-readable docs: overview, architecture, structure, local dev, deployment, conventions. |

The instrumentation **agent** your apps embed lives in a separate repo,
[`Packages/metriquee-netcore`](../Packages/metriquee-netcore) (checked out alongside this one).

## Documentation

New here? Read [`instructions/`](instructions/README.md) in order. Quick links:

- [01 — Overview](instructions/01-overview.md) · [02 — Architecture](instructions/02-architecture.md) · [03 — Repository structure](instructions/03-repository-structure.md)
- [04 — Local development](instructions/04-local-development.md) · [05 — Deployment](instructions/05-deployment.md) · [06 — Conventions](instructions/06-conventions.md)

Component detail: [`front/README.md`](front/README.md) · [`infrastructure/README.md`](infrastructure/README.md).

## Ports (compose defaults)

| URL | Service |
|---|---|
| http://localhost:3000 | Dashboard |
| http://localhost:5000 | Ingest API |
| http://localhost:5001 | Query API |
| http://localhost:15672 | RabbitMQ management |
| http://localhost:9001 | MinIO console |

Dev-only tools (Kibana, mongo-express, Nginx Proxy Manager) come with the dev overlay — see
[instructions/05-deployment.md](instructions/05-deployment.md). **Credentials in the compose files are
dev defaults — change them in `.env` for any real deployment.**

## Security in one glance

- Two separate credentials by design: apps ingest with an **`X-Api-Key`**; operators use an
  **email/password → bearer session**. No secrets in config.
- Apps are addressed by a non-secret `appId = SHA-256(apiKey)[..16]`; the raw key never appears in URLs.
- Alerting secrets live in Mongo and are write-only over the API; webhooks are HMAC-signed.

## Troubleshooting

- **Dashboard loads but shows no data / network errors** → the Query API must allow the dashboard
  origin. `CORS_ORIGIN_0` defaults to `http://localhost:3000`; set it to your real dashboard URL.
- **`docker compose` build can't find the dashboard** → run compose from `infrastructure/`; the
  `dashboard` service builds from `../front`.
- **Nothing ingests** → check the app's connection string and that the ingest API is reachable
  (`INGEST_API_PORT`, default `5000`). Keys are created via **Register app**.
- **Data looks empty after ingest** → ingestion is async; give the worker a few seconds to drain the
  queue, and confirm Elasticsearch/Mongo came up healthy (`docker compose ps`).

---

<div align="center">
<sub>Self-hosted · your data stays yours · built on .NET 9 + React.</sub>
</div>
