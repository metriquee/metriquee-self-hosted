# 04 — Local development

Two moving parts: the **backend stack** (in `infrastructure/`) and the **dashboard** (in `front/`).

## Fastest path — everything in Docker, published images

Use this when you're working on the dashboard or on an agent and just need a backend running:

```bash
cd infrastructure
./dev-env.sh                         # or .\dev-env.ps1 — writes .env with random passwords
docker compose up -d                 # pulls the release images, no compiling
```

Runs Elasticsearch, RabbitMQ, MongoDB, the ingest/worker/query APIs, and the dashboard. Open
**http://localhost:8380** (the dashboard; the Query API is at `/api` and ingest at `/ingest` on the
same port).

Add the dev/admin overlay (direct API and storage ports, Kibana, mongo-express, Nginx Proxy Manager) when you need it:

```bash
docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d
```

## Running your own changes in Docker

Add the build overlay to compile the four services from this checkout instead of pulling them. Local
builds are tagged `metriquee-local/*:dev` so they never shadow a pulled release:

```bash
cd infrastructure
docker compose -f docker-compose.yml -f docker-compose.build.yml up -d --build
```

Rebuild just what you touched by naming the service — e.g. `... up -d --build query-api`. Mix and
match freely: without the overlay a service runs the release image, with it your local build.

## Dashboard with hot reload

Run the SPA against the containerized (or locally-run) Query API:

```bash
cd front
npm install
npm run dev                          # http://localhost:5173
```

| Script | Purpose |
|---|---|
| `npm run dev` | Vite dev server (HMR) on :5173 |
| `npm run build` | Typecheck + production build to `dist/` |
| `npm run typecheck` | Type-check only |

No configuration needed: the SPA calls `/api/...` on its own origin and the dev server proxies that to
`http://localhost:5001`, the Query API's direct port from the dev overlay (point it elsewhere with
`VITE_DEV_API_TARGET`). Same-origin in dev and in
Docker alike, so CORS never enters the picture.

## Backend without containers

```bash
cd infrastructure
dotnet build Metriquee.sln -c Release
dotnet test  Metriquee.sln              # integration tests (Testcontainers) skip if Docker is absent
dotnet run   --project Metriquee.IngestApi
dotnet run   --project Metriquee.QueryApi
```

The end-to-end test with the sample API and the k6 load test run a whole stack: see
[tests/README.md](../tests/README.md).

## Ports (compose defaults)

| URL | Service | Stack |
|---|---|---|
| http://localhost:8380 | Dashboard (`/`), Query API (`/api`), ingest API (`/ingest`) | production |
| http://localhost:5000 | Ingest API, direct | dev only |
| http://localhost:5001 | Query API, direct | dev only |
| http://localhost:15672 | RabbitMQ management | dev only |
| localhost:27017 / :9200 / :5672 | MongoDB / Elasticsearch / AMQP | dev only |
| http://localhost:5601 | Kibana | dev only |
| http://localhost:8081 | mongo-express | dev only |
| http://localhost:81 | Nginx Proxy Manager | dev only |

There are no default passwords: `./dev-env.sh` / `.\dev-env.ps1` generates them into `.env` (look
there for the RabbitMQ, Kibana or mongo-express login). The storage services
publish host ports only with `docker-compose.dev.yml`; running the backend with `dotnet run` (above)
needs the dev overlay up so it can reach them on localhost.

## First run

On first dashboard load you **create the first operator account** (email + password), which becomes
the superadmin; after that registration is closed (re-open with `OperatorAuth__AllowRegistration=true`)
and everyone signs in; the session
lives in an httpOnly, SameSite=Strict cookie. Then **Register app** to mint an
ingest key + connection string for your instrumented app.
