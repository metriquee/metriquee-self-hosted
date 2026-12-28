# 03 — Repository structure

This is a **monorepo**: the dashboard and the backend share one git repository (with the full history
of both former repos preserved). The instrumentation agent stays in its own repository.

```
metriquee-self-hosted/
├─ front/                     # React + TS + Vite dashboard
│  ├─ src/
│  │  ├─ pages/               # Overview, Requests, Endpoints, Exceptions, Logs, Search, Metrics,
│  │  │                       #   Health, Uptime, SLOs, Trace, Alerts, AlertHistory, Apps, AppSettings,
│  │  │                       #   Settings, SystemStatus, SystemLogs, AuditLog, AuthGate, … (one CSS module each)
│  │  ├─ components/          # AppShell, Sidebar, TopBar, KpiTile, RequestDrawer, TraceWaterfall,
│  │  │                       #   ErrorBoundary, settings cards, modals, ui; charts/ (uPlot wrappers)
│  │  ├─ lib/                 # api, auth, appContext, hooks, queryClient, series, chartMath, time, types, format
│  │  ├─ App.tsx · main.tsx · index.css
│  ├─ capture/                # fixture API + script for screenshots without a backend
│  ├─ Dockerfile · nginx.conf · index.html · vite.config.ts · package.json
│  └─ README.md
│
├─ infrastructure/            # .NET 10 backend + compose stack
│  ├─ Metriquee.sln
│  ├─ Metriquee.Shared/       # contracts, RabbitMQ publisher, shared app registry
│  ├─ Metriquee.IngestApi/    # thin/fast ingestion API (X-Api-Key)
│  ├─ Metriquee.WorkerService/# async persistence + indexing + alert evaluation/delivery
│  ├─ Metriquee.QueryApi/     # operator read API (Mongo aggregates and bodies, ES search)
│  ├─ Metriquee.QueryApi.Tests/      # Query API (real MongoDB)
│  ├─ Metriquee.IngestApi.Tests/     # ingest API (real MongoDB + RabbitMQ)
│  ├─ Metriquee.WorkerService.Tests/ # worker (real MongoDB, RabbitMQ, Elasticsearch)
│  ├─ docker-compose.yml      # production stack (prebuilt GHCR images, pinned by METRIQUEE_VERSION)
│  ├─ docker-compose.dev.yml  # dev/admin overlay (direct API and storage ports, Kibana, mongo-express, NPM)
│  ├─ docker-compose.build.yml# build overlay: local source builds instead of the published images
│  ├─ install.sh · install.ps1 # guided installer (downloads compose files + pulls images)
│  ├─ backup.sh · backup.ps1   # backup: mongodump + incremental ES snapshot + .env → tar.gz
│  ├─ restore.sh · restore.ps1 # restore an archive (asks first), then start + health check
│  ├─ dev-env.sh · dev-env.ps1 # writes a local .env with random passwords
│  ├─ docs/query-api-design.md
│  └─ README.md · structure.md
│
├─ tests/                    # whole-stack tests (see tests/README.md)
│  ├─ e2e/run.mjs             # end to end with metriquee-sample: counts, masking, exceptions, alerts
│  ├─ e2e/node-sample.mjs     # its second app, metriquee-sample-node: the same, plus logs, metrics and health
│  ├─ load/run.mjs · ingest.js# k6 load test of a resource profile
│  └─ lib/stack.mjs           # throwaway stack + Query API client shared by both
│
├─ instructions/             # this documentation set
├─ .github/workflows/        # ci.yml (every PR), load.yml (nightly k6), release.yml (v* tags: images + release)
├─ docs/                     # banner and the README screenshots
├─ README.md · LICENSE · SECURITY.md · CONTRIBUTING.md
└─ .gitignore
```

Separate repositories, checked out next to this one for the end-to-end test:

```
metriquee-netcore/   # the Metriquee.NetCore SDK apps embed (github.com/metriquee/metriquee-netcore)
metriquee-sample/    # a sample API instrumented with it (github.com/metriquee/metriquee-sample)
metriquee-node/      # @metriquee/node, the Node.js SDK (github.com/metriquee/metriquee-node)
metriquee-sample-node/ # a sample Express app instrumented with it (github.com/metriquee/metriquee-sample-node)
```

## Where to make a change

| I want to change… | Go to |
|---|---|
| A dashboard screen or API call | `front/src/pages/` · `front/src/lib/api.ts` |
| How telemetry is ingested | `infrastructure/Metriquee.IngestApi/` |
| How telemetry is persisted / indexed / alerted | `infrastructure/Metriquee.WorkerService/` |
| What the dashboard can read | `infrastructure/Metriquee.QueryApi/` |
| Shared contracts / RabbitMQ / app registry | `infrastructure/Metriquee.Shared/` |
| The deployment stack or installer | `infrastructure/docker-compose*.yml` · `install.*` |

The definitive, file-by-file breakdown (with dependency and runtime-topology diagrams) is
[`../infrastructure/structure.md`](../infrastructure/structure.md).
