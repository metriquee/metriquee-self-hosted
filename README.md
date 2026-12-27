<div align="center">

<img src="docs/banner.svg" alt="Metriquee — self-hosted application telemetry you actually own." width="900">

Ship request, error, log, trace, metric, and health data from your apps to a stack that runs entirely on your
own infrastructure — then explore it in a fast operator dashboard. No SaaS, no per-seat pricing, no
data leaving your network.

<img src="docs/screenshots/overview.png" alt="Metriquee dashboard — application overview" width="900">

</div>

---

## What is this?

**Metriquee** is a lightweight, self-hosted alternative to hosted APM/observability tools. Your apps
embed a small agent that batches telemetry and ships it to your Metriquee stack; the stack persists,
indexes, and serves it to a dashboard your team signs into.

It's for teams who want request monitoring, error tracking, logs, tracing, runtime metrics, health,
uptime checks, SLOs, search, and alerting — **without** sending production data to a third party or
paying by the host.

This repository is the **monorepo** for the self-hosted platform: the dashboard (`front/`) and the
backend + deployment stack (`infrastructure/`), plus docs (`instructions/`).

## Highlights

- **Request monitoring** — path/method/status/latency per request, endpoint aggregation, overview KPIs, request/response body capture with field masking.
- **Error tracking** — exceptions captured, grouped by type and the app's own stack frames, and run through an issue workflow (assign, resolve, ignore, comment) with **regression detection** when a resolved issue comes back.
- **Logs** — the app's own `ILogger` entries with level, category and properties; log levels per category are changed from the dashboard without a restart.
- **Runtime metrics** — CPU, memory/working set, GC, thread-pool, requests/sec over time.
- **Health** — pluggable custom health checks rolled up per app.
- **Uptime & SLOs** — URL checks from the server (status, keyword, latency, TLS expiry) and SLOs over the app's own requests, with an error-budget chart and a fast-burn alert.
- **Full-text search** — Elasticsearch-backed search across events with highlights.
- **Alerting** — Telegram + webhook channels, threshold and event rules, cooldown, recovery, history.
- **Tracing** — OpenTelemetry spans over OTLP shown as a waterfall next to the requests, exceptions and logs of the same W3C `traceId`.
- **Tagging** — `environment` / `release` / `host` filters everywhere, plus the app's own user and tags on each request.
- **AI assistants** — an MCP server on every instance (off by default): Claude, ChatGPT, Cursor and Claude Code can ask about your errors, logs, requests and traces, with OAuth or an API token.
- **Operations** — users with viewer/admin/superadmin roles, single sign-on (OpenID Connect), API tokens, audit log, and a System status page that watches Metriquee itself.
- **Truly self-hosted** — one `docker compose` stack with a guided installer; no data leaves your infra.

## A look around the dashboard

### Requests

Every HTTP call with method, status, latency, and trace ID. Open any row for the full detail drawer —
timing, tags, headers, bodies, and a jump straight to the exception it threw. Sensitive fields are
masked on capture (note the `Cookie` header below).

|  |  |
|---|---|
| **HTTP requests** — filter by path, method, status class, or slow-only | **Request detail** — headers, bodies, tags, and the linked exception |
| <img src="docs/screenshots/requests.png" alt="HTTP requests list" width="430"> | <img src="docs/screenshots/request-detail.png" alt="Request detail drawer" width="430"> |

### Errors

Exceptions are grouped by type and the app's own stack frames (so "Order 41 not found" and "Order 42
not found" are one issue), then run through an issue workflow — resolve, ignore,
assign, comment — with the stack trace, the inner exception chain and recent occurrences on the group
page. A resolved issue that happens again is marked **Regressed**.

|  |  |
|---|---|
| **Exceptions** — grouped issues with status, counts, and first/last seen | **Exception detail** — stack trace, occurrences, and issue workflow |
| <img src="docs/screenshots/exceptions.png" alt="Exception groups" width="430"> | <img src="docs/screenshots/exception-detail.png" alt="Exception detail" width="430"> |

### Performance & health

|  |  |
|---|---|
| **Endpoints** — per-route throughput, error rate, and p50/p95/p99 | **Runtime metrics** — CPU, working set, GC collections, thread pool |
| <img src="docs/screenshots/endpoints.png" alt="Endpoints" width="430"> | <img src="docs/screenshots/metrics.png" alt="Runtime metrics" width="430"> |
| **Health** — custom checks rolled up per app, with status history | **Search** — full-text across all telemetry, with highlights |
| <img src="docs/screenshots/health.png" alt="Health checks" width="430"> | <img src="docs/screenshots/search.png" alt="Full-text search" width="430"> |

### Correlation & management

|  |  |
|---|---|
| **Trace** — the span waterfall of one `traceId`, with its requests and exceptions | **Logs** — the app's `ILogger` entries, filtered by level, category or property |
| <img src="docs/screenshots/trace.png" alt="Trace waterfall" width="430"> | <img src="docs/screenshots/logs.png" alt="Logs" width="430"> |
| **Uptime** — URL checks from the server, with uptime and latency over time | **SLOs** — objectives over the app's own requests and their error budget |
| <img src="docs/screenshots/uptime.png" alt="Uptime checks" width="430"> | <img src="docs/screenshots/slos.png" alt="SLOs" width="430"> |
| **Alerts** — Telegram and webhook channels, and the rules that use them | **Apps & API keys** — register apps and copy their connection string |
| <img src="docs/screenshots/alerts.png" alt="Alert channels and rules" width="430"> | <img src="docs/screenshots/apps.png" alt="Apps and API keys" width="430"> |
| **System status** — Metriquee's own services, stores and host | **Settings** — account, users, single sign-on, retention and storage |
| <img src="docs/screenshots/system-status.png" alt="System status" width="430"> | <img src="docs/screenshots/settings.png" alt="Settings" width="430"> |

## Quick start (≈5 minutes)

Metriquee runs from **prebuilt multi-arch images** (`linux/amd64` + `linux/arm64`) published to GHCR.
Nothing is compiled on your server — no .NET SDK, no Node, no source checkout, no `git`. Docker with
Compose is the only requirement.

### Install script (simplest)

The guided installer checks for Docker, downloads the compose files for the newest release, asks a
few questions (production vs development, credentials, ports), writes a `.env`, pulls the images, and
starts the stack.

**Linux / macOS**

```bash
curl -fsSL https://github.com/metriquee/metriquee-self-hosted/releases/latest/download/install.sh | bash
```

**Windows (PowerShell)**

```powershell
irm https://github.com/metriquee/metriquee-self-hosted/releases/latest/download/install.ps1 | iex
```

A given release: replace `latest/download` with `download/v1.2.3`. Each release's installers install
that release's images (never a floating `latest` tag); `SHA256SUMS` on the release checks the downloads.

### Manual (Docker Compose)

Grab the two files you actually need and go — no clone required:

```bash
mkdir metriquee && cd metriquee
curl -fsSLO https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/docker-compose.yml
curl -fsSL -o .env https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/.env.example
```

Then edit `.env` — at minimum set `METRIQUEE_VERSION` to the release you want and fill in every
`*_PASSWORD` (there are no default passwords; `openssl rand -hex 16` gives a good value) — and start it:

```bash
docker compose up -d
```

### Upgrading

Change `METRIQUEE_VERSION` in `.env`, then:

```bash
docker compose pull && docker compose up -d
```

Rolling back is the same edit in reverse. Data lives in named volumes and survives both.

### Building from source

Only needed if you're modifying Metriquee itself. Clone the repo and add the build overlay, which
swaps the published images for local builds:

```bash
docker compose -f docker-compose.yml -f docker-compose.build.yml up -d --build
```

Run it from `infrastructure/` — the `dashboard` service builds from the sibling `../front`.

### Then, either way

1. Open the dashboard at **http://localhost:8380** — or `http://<this-machine's-ip>:8380` from any
   other device on the network — and **create an operator account** (email + password).
2. Click **Register app** → copy the **connection string** it gives you.
3. Paste it into your instrumented app's `Metriquee:Sender:ConnectionString` (see the
   [.NET SDK, Metriquee.NetCore](https://github.com/metriquee/metriquee-netcore#readme)) and run your app. The connection string
   points at `/ingest` on whichever address you opened the dashboard on, so registering from
   `http://<lan-ip>:8380` gives apps on other machines `http://<lan-ip>:8380/ingest`. Override with
   `INGEST_BASE_URL` only when apps must reach ingest at a different address.
4. Watch requests, errors, and metrics show up in the dashboard.

Running it in production (server size, HTTPS, firewall, backups, upgrades, security checklist): [Production guide](instructions/05-deployment.md).

Want hot-reload while working on the dashboard itself? `cd front && npm install && npm run dev`
(http://localhost:5173).

## How it works

Telemetry flows one way — thin/fast ingestion up front, all the heavy work done asynchronously:

```mermaid
flowchart LR
    Agent["Your apps<br/>(Metriquee agent)"] -->|"X-Api-Key"| Ingest["Ingest API"]
    Ingest -->|"RabbitMQ"| Worker["Worker"]
    Worker --> Mongo[("MongoDB<br/>events + http_bodies")]
    Worker --> ES[("Elasticsearch")]
    Agent -->|"OTLP spans"| Ingest
    Dashboard["Dashboard"] -->|"session cookie"| Query["Query API"]
    Query --> Mongo & ES
```

The ingest API just validates the key and enqueues (`202`); the worker persists (request/response
bodies go to the Mongo `http_bodies` collection; there is no object storage) and indexes. The Query API
serves the dashboard: it reads telemetry and manages settings (apps, alerts, users) but never writes
telemetry. Full detail with diagrams:
[instructions/02-architecture.md](instructions/02-architecture.md).

## What's in this repo

| Path | What it is |
|---|---|
| [`front/`](front/) | React + TypeScript + Vite operator **dashboard** (SPA over the Query API). |
| [`infrastructure/`](infrastructure/) | .NET 10 **backend** — ingest API, worker, query API, shared library — plus the `docker compose` stack and installer. |
| [`instructions/`](instructions/) | Human- and AI-readable docs: overview, architecture, structure, local dev, deployment, conventions. |

The instrumentation **agent** your apps embed lives in a separate repo,
[metriquee-netcore](https://github.com/metriquee/metriquee-netcore) (the `Metriquee.NetCore` NuGet
package).

## Published images

Every tagged release builds these four images for `linux/amd64` and `linux/arm64`, so the same
compose file works on an x86 VPS, a Graviton instance, and an Apple Silicon laptop:

| Service | Image |
|---|---|
| Ingest API | `ghcr.io/metriquee/ingest-api` |
| Worker | `ghcr.io/metriquee/worker-service` |
| Query API | `ghcr.io/metriquee/query-api` |
| Dashboard | `ghcr.io/metriquee/dashboard` |

Tags are `1.2.3` (exact), `1.2` and `1` (floating), `latest`, and `sha-<commit>`. Each release carries
signed build provenance you can verify before deploying:

```bash
gh attestation verify oci://ghcr.io/metriquee/query-api:1.2.3 --owner metriquee
```

Nothing host-specific is baked into any image: the dashboard bundle calls its own origin and its nginx
resolves the Query API at container start, so one image works from `localhost`, a LAN IP, or behind
your own TLS without a rebuild.

**Which build am I running?** The dashboard shows it in the sidebar footer and on **Settings → Build**;
the Query API answers `GET /api/version`. The version is stamped into the image itself, so it stays
honest even if `.env` says otherwise — a build from source reports "Unreleased build" rather than
claiming a release.

The stack also sets `restart: unless-stopped` on every long-running service, so it survives a host
reboot on its own.

## Documentation

New here? Read [`instructions/`](instructions/README.md) in order. Quick links:

- [01 — Overview](instructions/01-overview.md) · [02 — Architecture](instructions/02-architecture.md) · [03 — Repository structure](instructions/03-repository-structure.md)
- [04 — Local development](instructions/04-local-development.md) · [05 — Production guide](instructions/05-deployment.md) · [06 — Conventions](instructions/06-conventions.md)

Component detail: [`front/README.md`](front/README.md) · [`infrastructure/README.md`](infrastructure/README.md).

## One port

Everything is served on **one port, `METRIQUEE_PORT` (default 8380)**:

| Path | Service |
|---|---|
| http://localhost:8380/ | Dashboard |
| http://localhost:8380/api | Query API |
| http://localhost:8380/ingest | Ingest API (apps send telemetry here) |
| http://localhost:8380/mcp | MCP server for AI assistants (404 until it is turned on) |

It is plain HTTP. For HTTPS put Caddy, nginx or Traefik in front: see
[instructions/05-deployment.md](instructions/05-deployment.md). No other service publishes a host port in
production. Direct API ports (5000/5001), storage ports and the
dev-only tools (RabbitMQ management, Kibana, mongo-express, Nginx Proxy Manager) come with the dev overlay — see
[instructions/05-deployment.md](instructions/05-deployment.md). **There are no default passwords:** the
installer generates them, and for local development `infrastructure/dev-env.sh` (or `dev-env.ps1`)
writes a `.env` with random ones.

## Security in one glance

- Two separate credentials by design: apps ingest with an **`X-Api-Key`**; operators use an
  **email/password (or single sign-on) → httpOnly session cookie**, scripts a personal API token. No
  secrets in config.
- Roles (viewer, admin, superadmin) decide who may change what; sign-ins, user and key changes are
  kept in the audit log.
- Apps are addressed by a fixed, non-secret `appId` (a GUID); ingest keys are stored hashed and shown once.
- AI assistants (MCP) are off until a superadmin turns them on; each person signs in with their own account,
  read-only by default, and every call is in the audit log.
- Alerting secrets are encrypted at rest (AES-256-GCM) and shown masked; webhooks are HMAC-signed.

## Troubleshooting

- **Dashboard loads but shows no data / network errors** → the dashboard calls the Query API
  same-origin (its nginx proxies `/api/` to the `query-api` container), so this is never a CORS
  problem. Check that the dashboard container can actually reach the API:
  `docker compose exec dashboard wget -qO- http://query-api:8080/health/ready`.
- **`docker pull` says `denied` / `manifest unknown`** → check `METRIQUEE_VERSION` in `.env` matches a
  published release, and that you're online. The images are public; no `docker login` is needed.
- **Building from source can't find the dashboard** → run compose from `infrastructure/` with the
  build overlay (`-f docker-compose.yml -f docker-compose.build.yml`); the `dashboard` service builds
  from `../front`, so the full checkout has to be present.
- **Nothing ingests** → check the app's connection string and that `http://<host>:8380/ingest` is
  reachable from the app's machine. Keys are created via **Register app**. If the connection
  string says `localhost` but the app runs on another machine, you registered it from a dashboard
  opened at `localhost` — re-open the dashboard on the address other machines use and copy the
  connection string again.
- **Data looks empty after ingest** → ingestion is async; give the worker a few seconds to drain the
  queue, and confirm Elasticsearch/Mongo came up healthy (`docker compose ps`).

## License

Metriquee self-hosted is licensed under the [GNU Affero General Public License v3.0](LICENSE)
(AGPL-3.0). You can run, change and share it freely; if you offer a changed version to others over a
network, you must make your changed source available to them under the same license. The .NET SDK
([metriquee-netcore](https://github.com/metriquee/metriquee-netcore)) is a separate package under
Apache-2.0, so adding it to your own app puts no AGPL obligations on that app.

## Server requirements

It depends on volume, but **8 vCPU, 16 GB RAM and 500 GB NVMe** is enough to start: up to 10 apps
and up to 5 million requests a day.

- **Medium** (10–50 apps, up to 30 million requests a day): 16 vCPU, 64 GB RAM, 2–4 TB NVMe
- **Large** (50+ apps, up to 100 million requests a day): 32 vCPU, 128 GB RAM, 8 TB NVMe, 10 Gbit network

---

<div align="center">
<sub>Self-hosted · your data stays yours · built on .NET 10 + React.</sub>
</div>
