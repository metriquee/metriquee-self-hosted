# 04 — Local development

Two moving parts: the **backend stack** (in `infrastructure/`) and the **dashboard** (in `front/`).

## Fastest path — everything in Docker

```bash
cd infrastructure
cp .env.example .env                 # optional; dev defaults work without it
docker compose up -d --build         # core stack + dashboard
```

This builds and runs Elasticsearch, RabbitMQ, MongoDB, MinIO, the collector/worker/query APIs, and the
dashboard (built from `../front`). Open **http://localhost:3000**.

Add the dev/admin overlay (nginx proxy, Kibana, mongo-express, Nginx Proxy Manager) when you need it:

```bash
docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d --build
```

## Dashboard with hot reload

Run the SPA against the containerized (or locally-run) Query API:

```bash
cd front
npm install
cp .env.example .env                 # optional — defaults to http://localhost:5001
npm run dev                          # http://localhost:5173
```

| Script | Purpose |
|---|---|
| `npm run dev` | Vite dev server (HMR) on :5173 |
| `npm run build` | Typecheck + production build to `dist/` |
| `npm run typecheck` | Type-check only |

`VITE_QUERY_API_BASE` (in `front/.env`) points the SPA at the Query API. For a real deployment, set the
Query API's `Cors__Origins__0` to your dashboard URL.

## Backend without containers

```bash
cd infrastructure
dotnet build Metriquee.sln -c Release
dotnet test  Metriquee.QueryApi.Tests    # integration tests skip if Docker is absent
dotnet run   --project Metriquee.CollectorApi
dotnet run   --project Metriquee.QueryApi
```

## Ports (compose defaults)

| URL | Service | Stack |
|---|---|---|
| http://localhost:3000 | Dashboard | production |
| http://localhost:5000 | Collector API (ingest) | production |
| http://localhost:5001 | Query API | production |
| http://localhost:15672 | RabbitMQ | production |
| http://localhost:9001 | MinIO console | production |
| http://localhost:8080 | nginx (reverse proxy → collector) | dev only |
| http://localhost:5601 | Kibana | dev only |
| http://localhost:8081 | mongo-express | dev only |
| http://localhost:81 | Nginx Proxy Manager | dev only |

Credentials shown in the READMEs are dev defaults — override them in `.env`.

## First run

On first dashboard load you **create an operator account** (email + password) or sign in; the session
token is kept in `localStorage` and sent as `Authorization: Bearer`. Then **Register app** to mint an
ingest key + connection string for your instrumented app.
