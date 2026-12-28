# Metriquee.QueryApi

The operator-facing **query API** for the self-hosted dashboard. It reads the telemetry that the
ingest API → RabbitMQ → worker persists into **MongoDB** (events, and request/response bodies
in `http_bodies`) and **Elasticsearch** (the `log-events` full-text index), and serves it as aggregated,
paginated JSON.

Full endpoint contract and rationale: [`../docs/query-api-design.md`](../docs/query-api-design.md).

## Auth

| Concern | Credential |
|---|---|
| Ingestion (`/api/logs` on the ingest API) | `X-Api-Key` header |
| Query (everything here) | `mq_session` cookie (httpOnly, SameSite=Strict), or a personal API token: `Authorization: Bearer mq_pat_…` |

Operators register / sign in with email + password (`POST /api/auth/register` | `/api/auth/login`),
which sets the session cookie. Accounts and sessions live in Mongo (passwords PBKDF2-hashed, session
tokens stored hashed). `/api/auth/*`, `/health/live` and `/health/ready` are unauthenticated.

Apps are addressed by a fixed, non-secret `appId` (a GUID given at registration), created via
`POST /api/apps` and stored in the shared `app_registry`. An app can have several ingest keys, stored
hashed; a raw key is shown once and never appears in URLs.

## Endpoints

All under `/api` (except `/api/auth/*`), operator-authenticated, scoped by `appId`, with `from`/`to`
(ISO-8601 UTC, default last hour) and cursor paging where noted. The overview, http, endpoints,
exceptions, metrics and health routes also accept optional `env` and `release` filters (the values an
app reports as resource tags — see `GET .../dimensions`).

| Method | Path | Purpose |
|--------|------|---------|
| POST | `/api/auth/register` / `/api/auth/login` | Create an operator account / sign in; returns a session token. Body `{ email, password }`. |
| POST | `/api/auth/logout` | Revoke the presented session token. |
| GET / POST | `/api/auth/tokens` | Your personal API tokens (no values) / create one: `{ name, expiresInDays: 30\|90\|365\|null, readOnly }`, returns the token once. Browser session only. |
| DELETE | `/api/auth/tokens/{id}` | Revoke one of your tokens. |
| GET | `/api/apps` | Apps reporting in: `appId`, name, last-seen, health, and `connectionString`. |
| POST | `/api/apps` | Register an app: mints an ingest key, returns a ready-to-paste `connectionString`. Body `{ name, env? }`. |
| PUT | `/api/apps/{appId}` | Rename an app (name only; `connectionString`/`appId` are immutable). Body `{ name }`. |
| DELETE | `/api/apps/{appId}` | Delete an app: invalidates its ingest key and removes it from the list. |
| GET | `/api/apps/{appId}/overview` | Volume, RPS, 4xx/5xx rate, latency p50/p95/p99, health, CPU/mem. |
| GET | `/api/apps/{appId}/http` | Filterable request list (`path,route,method,status,minDuration,user,tag,cursor,limit`); sampled requests carry a `weight` and every count sums it. |
| GET | `/api/apps/{appId}/http/{eventId}` | Full request detail incl. headers + bodies. |
| GET | `/api/apps/{appId}/endpoints` | Per route template + `method`: count, 4xx % and 5xx %, latency percentiles, average RPS over the minutes with traffic. |
| GET | `/api/apps/{appId}/exceptions` | Groups by `type`+`message` with workflow state (`type,path,status,assignee,cursor`). `status` = `open\|resolved\|ignored\|regressed\|unresolved`. |
| GET | `/api/apps/{appId}/exceptions/{groupId}` | Group header + workflow + recent occurrences + inner chain + comments. |
| PATCH | `/api/apps/{appId}/exceptions/{groupId}` | Update issue workflow: `{ status?, assignee?, resolvedInRelease?, ignoredUntil?, linkedIssueUrl? }` (`status` ∈ open/resolved/ignored; `assignee` `""`=clear). |
| POST | `/api/apps/{appId}/exceptions/{groupId}/comments` | Append an operator comment: `{ text }`. |
| GET | `/api/apps/{appId}/search` | Full-text + filterable search over the Elasticsearch `log-events` index: `q` (full-text, with highlights), `type` (comma list of `http\|exception\|log\|health`), `minLevel` (log hits only), `path`, `method`, `status`, `traceId`, `from`/`to`, `env`/`release`, `cursor`, `limit`. Hits: `{ id, timestamp, eventType, traceId, path, method, statusCode, durationMs, exceptionType?, exceptionMessage?, environment?, release?, host?, highlights[] }`. |
| GET | `/api/apps/{appId}/traces/{traceId}` | HTTP event + exceptions sharing a `traceId`. |
| GET | `/api/apps/{appId}/metrics` | Time-bucketed series (`series=cpu,memory,gc,threadpool,eventloop,rps&step=5m`). |
| GET | `/api/apps/{appId}/health` | Current status + entries + timeline. |
| GET / POST | `/api/alerts/channels` | List / create notification channels (`telegram`, `webhook`). Secrets write-only (masked on read). |
| PUT / DELETE | `/api/alerts/channels/{id}` | Update / delete a channel. On update a secret left `null` is kept, `""` clears it. |
| POST | `/api/alerts/channels/{id}/test` | Send a test message through the channel; returns `{ success, error }`. Works even if disabled. |
| GET / POST | `/api/alerts/rules` | List all rules / create a rule (`appId` defaults to `*` = all apps). |
| GET / POST | `/api/apps/{appId}/alerts/rules` | List rules for an app (incl. global) / create one scoped to it. |
| PUT / DELETE | `/api/alerts/rules/{id}` | Update / delete a rule. `conditionType` ∈ new-exception-issue, exception-regression, health-degraded, error-rate, latency-p95, no-data, cpu, memory. |
| GET | `/api/apps/{appId}/alerts/history` | Fired / recovered alerts for an app, most-recent-first (`from`/`to`, `cursor`, `limit`). Each: `{ id, ruleName, conditionType, severity, summary, observed?, environment?, isRecovery, firedAt, deliveries[] }`; a delivery is `{ channelId, channelName, type, success, error? }`. |
| GET | `/api/connection` | Settings → Connection: the ingest address and the shape of an app's connection string (`<api-key>` where the key goes). |
| GET | `/api/storage` | Settings → Storage: default retention, every app's retention, estimated Mongo and search size. |
| GET | `/api/admin/apps` | Read-only admin. |
| GET | `/api/version` | Build this container is running (`version`, `revision`). Baked in at image build time; `0.0.0-dev` for source builds. Authenticated on purpose — an exact version is a targeting aid on a public instance. |
| GET | `/health/live` / `/health/ready` | Liveness / readiness: MongoDB, Elasticsearch, RabbitMQ (unauthenticated, internal only). |

Errors are RFC7807 `problem+json`: `400` (bad params), `401` (auth), `404` (unknown app/event/group),
`503` (storage down — retryable; covers MongoDB **and** Elasticsearch outages). OpenAPI (Development):
`GET /openapi/v1.json`.

> **Search privacy:** the `q` full-text query matches the worker's `SearchText`, which for HTTP events
> concatenates captured headers and request/response bodies. Highlights can therefore surface body
> text. Bodies are only present when the agent has body capture enabled (and are masked/truncated
> there); an empty/not-yet-created index returns no results rather than an error.

> **Alerting:** these endpoints manage alert **channels** and **rules**, send a test message, and read
> **history**; the actual rule evaluation + delivery (inline detection, the scheduled threshold evaluator,
> the `alerts` queue, cooldown/recovery and the `alert_history` writes this endpoint reads) runs in the
> worker — see [`../README.md`](../README.md#alerting). Channel secrets (Telegram `botToken`, webhook
> `secret`) are stored in Mongo (`alert_channels`) and **write-only** over the API — reads expose only a
> `…Set` flag. Webhook payloads are signed `X-Metriquee-Signature: sha256=<hmac>` when a secret is set;
> only `http(s)` webhook URLs are accepted. Encryption-at-rest for the stored secrets is a deployment
> concern.

## Configuration (env overrides use `__`)

```jsonc
{
  "Mongo":   { "ConnectionString": "...", "Database": "logging" },
  "RabbitMQ": { "Host": "rabbitmq", "Username": "...", "Password": "..." }, // app/key change events for the ingest API
  "ElasticSearch": { "Url": "http://elasticsearch:9200", "Username": "...", "Password": "...", "Index": "log-events" }, // same cluster the worker indexes into
  "OperatorAuth": { "IdleTimeoutHours": 24, "MaxLifetimeHours": 168 }, // session ends after 24h idle, 7 days at most
  "Ingest":  { "BaseUrl": "" },                      // ingest URL put into connection strings; empty = <request host>/ingest
  "QueryLimits": { "DefaultPageSize": 50, "MaxPageSize": 200, "MaxRangeDays": 31 }
}
```

Apps/keys and operator accounts are **not** in config — they live in Mongo. The committed
`appsettings.json` has no credentials; the Mongo connection string, the Elasticsearch
login and the RabbitMQ login come from env vars (compose fills them from `.env`).

## Run

```bash
docker compose up -d                         # whole stack, from the published images
dotnet run --project Metriquee.QueryApi      # query API only (needs Mongo reachable; RabbitMQ for app create/delete events)
dotnet test Metriquee.QueryApi.Tests         # integration tests skip if Docker is absent

# run this checkout's query API in the stack instead of the published image:
docker compose -f docker-compose.yml -f docker-compose.build.yml up -d --build query-api
```

In compose the query API is on **http://localhost:8380/api** (through the dashboard's nginx). Sign in (curl keeps the session cookie in a
jar), then call it:

```bash
curl -s -c jar.txt -X POST http://localhost:8380/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"you@example.com","password":"…"}'
curl -s -b jar.txt http://localhost:8380/api/apps
```

For scripts, create a personal API token in **Settings → Account → API tokens** (read-only, or with your
role; it expires after 30/90/365 days or never) and send it as a bearer token:

```bash
curl -s -H "Authorization: Bearer mq_pat_…" http://localhost:8380/api/apps
```
