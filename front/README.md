# Metriquee Dashboard (React)

The operator dashboard for the [Metriquee](../infrastructure/README.md) self-hosted telemetry
platform — a **React + TypeScript + Vite** SPA over the read-only **Query API** (`Metriquee.QueryApi`).

## Quick start

```bash
npm install
cp .env.example .env        # optional — defaults to http://localhost:5001
npm run dev                 # http://localhost:5173
```

Make sure the backend is running (`docker compose up -d --build` in `../infrastructure`). On first
load you **create an operator account** (email + password) or **sign in**; the session token is kept
in `localStorage` and sent as `Authorization: Bearer`.

| Script | Purpose |
|---|---|
| `npm run dev` | Vite dev server (HMR) on :5173 |
| `npm run build` | Typecheck + production build to `dist/` |
| `npm run typecheck` | Type-check only |

Config: `VITE_QUERY_API_BASE` (`.env`) points at the Query API. Set the Query API's `Cors__Origins__0`
to your dashboard URL for a real deployment.

## Screens

| Screen | Query API |
|---|---|
| Sign in / Register | `POST /api/auth/{register,login,logout}` |
| Apps & API keys | `GET /api/apps` · `POST /api/apps` (register) · `PUT`/`DELETE /api/apps/{id}` (rename / delete) |
| Overview | `GET /apps/{id}/overview` + `/metrics` |
| HTTP requests + drawer | `GET /apps/{id}/http` · `/http/{eventId}` · `/traces/{traceId}` |
| Endpoints | `GET /apps/{id}/endpoints` |
| Exceptions + detail | `GET /apps/{id}/exceptions` · `/exceptions/{groupId}` |
| Runtime metrics | `GET /apps/{id}/metrics` |
| Health | `GET /apps/{id}/health` |
| Settings | `GET /api/admin/retention` |

The top bar's **environment** and **release** pickers (sourced from `GET /apps/{id}/dimensions`) are
global filters: once set they scope Overview, HTTP, Endpoints, Exceptions, Metrics and Health to that
environment/release. They appear only for apps whose agent reports those resource tags.

## Registration

"Register app" (Apps page → `POST /api/apps`) mints an ingest key and returns a **connection string**
— ingest API endpoint + key in one value, shown in the dialog and re-copyable from the Apps list. Paste
it into the instrumented app's `Metriquee:Sender:ConnectionString` (see the
[agent package](../../Packages/metriquee-netcore/README.md)).

## Docker

`docker compose up -d --build dashboard` (from `../infrastructure`) serves the SPA on
**http://localhost:3000**. The Query API base is baked at build time via the `VITE_QUERY_API_BASE`
build arg (default `http://localhost:5001`).
