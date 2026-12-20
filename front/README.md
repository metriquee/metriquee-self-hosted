# Metriquee Dashboard (React)

The operator dashboard for the [Metriquee](../infrastructure/README.md) self-hosted telemetry
platform — a **React + TypeScript + Vite** SPA over the **Query API** (`Metriquee.QueryApi`).

## Quick start

```bash
npm install
npm run dev                 # http://localhost:5173, proxying /api to :5001
```

Make sure the backend is running (`docker compose up -d` in `../infrastructure` — it pulls the
release images, so there is nothing to compile just to get an API to develop against). On first
load you **create an operator account** (email + password) or **sign in**; the session lives in an
httpOnly, SameSite=Strict cookie that page scripts cannot read.

| Script              | Purpose                                                                  |
| ------------------- | ------------------------------------------------------------------------ |
| `npm run dev`       | Vite dev server (HMR) on :5173                                           |
| `npm run build`     | Typecheck + production build to `dist/`                                  |
| `npm run typecheck` | Type-check only                                                          |
| `npm run lint`      | ESLint (TypeScript, hooks, jsx-a11y)                                     |
| `npm run format`    | Prettier (`format:check` only checks)                                    |
| `npm test`          | Vitest unit tests (`src/**/*.test.ts`)                                   |
| `npm run capture`   | Screenshots of every page against fixture data (see `capture/README.md`) |

Config: none. The dashboard always calls `/api/...` on its own origin, and `npm run dev` proxies that
to `http://localhost:5001` (override with `VITE_DEV_API_TARGET`). Because it is same-origin, CORS
never applies and no API host is baked into the bundle.

## Screens

| Screen                 | Query API                                                                                          |
| ---------------------- | -------------------------------------------------------------------------------------------------- |
| Sign in / Register     | `POST /api/auth/{register,login,logout}`                                                           |
| Apps & API keys        | `GET /api/apps` · `POST /api/apps` (register) · `PUT`/`DELETE /api/apps/{id}` (rename / delete)    |
| Overview               | `GET /apps/{id}/overview` + `/metrics`                                                             |
| HTTP requests + drawer | `GET /apps/{id}/http` · `/http/{eventId}` · `/traces/{traceId}`                                    |
| Endpoints              | `GET /apps/{id}/endpoints`                                                                         |
| Exceptions + detail    | `GET /apps/{id}/exceptions` · `/exceptions/{groupId}`                                              |
| Runtime metrics        | `GET /apps/{id}/metrics`                                                                           |
| Health                 | `GET /apps/{id}/health`                                                                            |
| Logs                   | `GET /apps/{id}/logs` · `/logs/categories`                                                         |
| Search                 | `GET /apps/{id}/search`                                                                            |
| Trace                  | `GET /apps/{id}/traces/{traceId}` (spans, HTTP events, exceptions)                                 |
| Uptime                 | `GET/POST /apps/{id}/uptime` · `PUT`/`DELETE /uptime/{checkId}` · `/uptime/{checkId}/history`      |
| SLOs                   | `GET/POST /apps/{id}/slos` · `GET`/`PUT`/`DELETE /slos/{sloId}`                                    |
| Alerts + history       | `/api/alerts/channels` · `/api/alerts/rules` · `GET /apps/{id}/alerts/history`                     |
| App settings           | `GET/PUT /apps/{id}/retention` · `GET/PUT/DELETE /apps/{id}/log-levels` · `GET /api/jobs/{jobId}`  |
| Settings               | account, sessions, API tokens, users, SSO, `GET /api/storage`, retention defaults, failed messages |
| System status / logs   | `GET /api/system/status` · `GET /api/system/logs`                                                  |
| Audit log              | `GET /api/system/audit`                                                                            |

The top bar's **environment** and **release** pickers (sourced from `GET /apps/{id}/dimensions`) are
global filters: once set they scope Overview, HTTP, Endpoints, Exceptions, Metrics and Health to that
environment/release. They appear only for apps whose agent reports those resource tags.

## Registration

"Register app" (Apps page → `POST /api/apps`) mints an ingest key and returns a **connection string**
— ingest API endpoint + key in one value, shown in the dialog and re-copyable from the Apps list. Paste
it into the instrumented app's `Metriquee:Sender:ConnectionString` (see the
[.NET SDK](https://github.com/metriquee/metriquee-netcore#readme)).

## Docker

`docker compose up -d dashboard` (from `../infrastructure`) serves the SPA on
**http://localhost:8380**, and from `http://<host-ip>:8380` for any other device on the network. That
runs the published `ghcr.io/metriquee/dashboard` image; to run _this_ checkout instead, add the build
overlay:

```bash
docker compose -f docker-compose.yml -f docker-compose.build.yml up -d --build dashboard
```

The image bundles nginx, the single entry point of an install: it serves the static build, proxies
`/api/` to `query-api:8080` and `/ingest/` to `ingest-api:8080` (prefix stripped). Nothing about the API host is
baked into the JS, so the same image works at any address without rebuilding — which is exactly what
makes shipping one prebuilt dashboard image viable.
