# 05 — Deployment

## Guided installer (recommended)

The installer checks for Docker, fetches the project if needed, asks a few questions (production vs
development, credentials, ports), writes a `.env`, and starts the stack. Run from `infrastructure/`:

**Linux / macOS**
```bash
curl -fsSL https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/install.sh | bash
```

**Windows (PowerShell)**
```powershell
irm https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/install.ps1 | iex
```

> Note: the installer's build-from-source path fetches the dashboard and backend and lays them out as
> sibling `front/` and `infrastructure/` folders (the compose `dashboard` service builds from
> `../front`). `git` is required for the standalone download.

## Manual

```bash
cd infrastructure
cp .env.example .env          # then edit credentials/ports for a real deployment
docker compose up -d --build  # production (core services only)
```

## Production vs development

The stack is split into two compose files so production users only run the core platform:

| File | Contents |
|---|---|
| `docker-compose.yml` | **Production** — Elasticsearch, RabbitMQ, MongoDB, MinIO, ingest/worker/query APIs, dashboard. |
| `docker-compose.dev.yml` | **Dev/admin overlay** — nginx reverse proxy, Kibana, mongo-express, Nginx Proxy Manager. |

```bash
# Production
docker compose up -d --build

# Development (core + admin tools)
docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d --build
```

In production there is no bundled proxy: apps ingest directly to the ingest API (`INGEST_API_PORT`,
default `5000`), or you put your own ingress/TLS in front and set `INGEST_BASE_URL` accordingly. The
dev overlay adds an nginx convenience proxy on `INGEST_PORT` (default `8080`).

## Configuration & secrets

- All credentials and host ports are overridable via `infrastructure/.env` (see `.env.example`). The
  compose files keep working with built-in dev defaults when no `.env` is present — **change the
  passwords for any real deployment.**
- App settings are environment-overridable (`Section__Key` / `Section__Key__0`); committed
  `appsettings.json` files carry **dev defaults only**.
- Alerting secrets (Telegram `botToken`, webhook `secret`) live in Mongo and are write-only over the
  API; encryption-at-rest is a deployment concern. Signed webhooks use
  `X-Metriquee-Signature: sha256=<hmac>`.

See [`../infrastructure/README.md`](../infrastructure/README.md) for the full port/credential tables.
