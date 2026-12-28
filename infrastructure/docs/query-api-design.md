# Metriquee Query API — Design Doc

> Status: **implemented** in `Metriquee.QueryApi` (see its `README.md`). This doc is the rationale
> + contract; it was confirmed before coding.
> Scope: the operator-facing **query API** for the self-hosted dashboard, built on the
> storage already running in this repo (**MongoDB + Elasticsearch**; request/response bodies live in the Mongo `http_bodies` collection, there is no object storage). The ingestion
> side (`POST /api/logs` → RabbitMQ → Worker → Mongo/ES) already exists and is **not
> rebuilt** here — it is only documented for context and touched in two minimal, justified
> spots (see §4).

---

## 1. Decisions & deviations from the source prompt

The prompt (`04-claude-code-selfhost-collector-apis.md`) recommends a *fresh* PostgreSQL/Timescale
ingest service. This repo already ships a working Mongo/ES pipeline, so per the chosen approach we
**reuse that storage** and add the query layer on top. Concrete deviations, with reasons:

| Prompt recommendation | What we do | Why |
|---|---|---|
| PostgreSQL/TimescaleDB | Reuse MongoDB (events + `http_bodies`) + Elasticsearch (search) | Ingestion already persists here; rewriting the data layer is out of scope. |
| Continuous aggregates / rollup tables | **On-demand aggregation** via Mongo aggregation pipeline (`$percentile`, `$dateTrunc`); rollup collection documented as the scale path | Self-host volumes are modest; avoids a second write path. Rollups are a clean later add. |
| Store API-key **hashes only** | `appId` exposed in URLs is a non-secret SHA-256 hash of the key; the raw key lives in the shared Mongo `app_registry` (created from the dashboard, same registry the ingest API trusts) and, as today, inside event documents | Events already store the raw `ApiKey`. The hash keeps the secret out of dashboard URLs without a schema migration. *(Update: keys were originally read from config; they now live only in the `app_registry`.)* |
| EF Core / Dapper | MongoDB.Driver + Elastic clients (already referenced by the worker) | Same drivers, same team skills. |

**Assumptions**
- The agent sends UTC (`...Z`) timestamps (per the contract examples).
- Operators authenticate separately from ingestion (admin bearer token), as the prompt requires.
- `appId` is derived from the API key; an app must be present in the QueryApi's config registry to
  be queryable (so the hash can be resolved back to a key for scoping). Apps that report but aren't
  registered are listed as "unregistered" in `GET /api/apps` but not drillable.

---

## 2. Project shape

New project **`Metriquee.QueryApi`** (ASP.NET Core Minimal API, .NET 10), added to `Metriquee.sln`:

```
Metriquee.QueryApi/
  Program.cs                      // DI, auth, OpenAPI, health, endpoint mapping
  Auth/OperatorAuthFilter.cs      // session cookie, validated via OperatorSessionStore
  Apps/AppRegistry.cs             // appId <-> apiKey/name map from config
  Infrastructure/
    MongoModule.cs                // client + DateTimeOffset serializer alignment (§4)
    MongoIndexInitializer.cs      // idempotent index creation (IHostedService)
    BodyStore.cs / ElasticModule.cs
  Endpoints/                      // one file per resource group (apps, http, exceptions, ...)
  Models/                         // response DTOs + cursor + paging envelope
  Reads/                          // Mongo aggregation/query services per resource
  appsettings.json
  Dockerfile
```

Compose: the existing `query-api` stub is now active, built from `Metriquee.QueryApi/Dockerfile`,
depending on `mongo` + `elasticsearch`. It publishes no host port: the dashboard's nginx proxies `/api`
to it, and `/ingest` (prefix stripped) to the ingest API, all on the one `METRIQUEE_PORT` (8380). The
dev overlay also publishes it directly on `5001`.

---

## 3. AuthN/Z, tenancy, paging (cross-cutting)

- **Operator auth** — the `mq_session` cookie (httpOnly, SameSite=Strict, Secure over HTTPS). Operators
  register / sign in with email + password (`POST /api/auth/register` | `/api/auth/login`), which sets
  it (accounts + hashed sessions live in Mongo). Missing/invalid → `401`. Writes whose `Origin` names
  another host → `403`. Scripts use a **personal API token** instead (`Authorization: Bearer mq_pat_…`,
  Settings → Account; `GET|POST /api/auth/tokens`, `DELETE /api/auth/tokens/{id}`): name, expiry 30/90/365
  days or never, and either the owner's current role or read-only (acts as a viewer, GET only). Stored as a
  SHA-256 hash and shown once; last use is recorded; deleting the account deletes its tokens. Tokens cannot
  manage tokens, sessions or the password (`403`), and writes made with one name it in the audit log
  (`details.via`). At most 20 per operator. **SSO** (one OpenID Connect provider, superadmin-configured at
  `GET|PUT /api/settings/sso`): `GET /api/auth/sso` says whether the sign-in screen offers it;
  `/api/auth/sso/start` redirects to the provider (code flow + PKCE, state and nonce kept in `sso_logins` for
  10 min and bound to the browser by the `mq_sso` cookie), `/api/auth/sso/callback` validates the ID token,
  signs in (or creates the account: invited emails, or viewers from allowed domains) and redirects to `/`, or to
  `/?sso_error=…`. This is **separate** from the ingest
  `X-Api-Key`; ingest keys cannot read the query API. `/api/auth/*`, `GET /health/live`, `/health/ready` and
  OpenAPI are unauthenticated.
- **Tenancy / `appId`** — `appId` is a fixed GUID given at registration; it never changes, however
  many ingest keys the app has or rotates. `AppRegistry` maps `appId → { name, env }` from the shared
  Mongo `app_registry`, where apps are created at runtime via `POST /api/apps` (see the Apps table in
  §6). Keys are stored there only as SHA-256 hashes. Telemetry is stored and filtered by `AppId`;
  unknown `appId` → `404`.
- **Time range** — `from`/`to` are ISO-8601 UTC. Defaults: `to = now`, `from = to − 1h`. `to < from`
  or range > a configurable max (default 31d) → `400`.
- **Pagination** — opaque cursor: base64url of `{ ts, id }` of the last row; sort is
  `(timestamp desc, _id desc)`. Response envelope: `{ items: [...], nextCursor: string|null }`.
  `limit` query param (default 50, max 200).
- **Errors** — RFC7807 `application/problem+json`: `400` (bad params/body), `401` (auth),
  `404` (unknown app/event/group), `503` (storage unavailable — retryable).

---

## 4. Two minimal touches to existing code (required for queryability)

These are the **only** changes outside the new project. Both are justified by "the data must be
queryable," not feature changes:

1. **`DateTimeOffset` serializer alignment.** The Mongo C# driver does **not** serialize
   `DateTimeOffset` as a native BSON date by default, so time-range filters and `$dateTrunc`
   bucketing don't work against the stored `Timestamp`. Register
   `new DateTimeOffsetSerializer(BsonType.DateTime)` **globally** (stores the UTC instant). Because
   read and write serializers must agree, this registration is added in a small shared helper called
   from **both** the Worker (`Program.cs`) and the QueryApi. Effect on existing data: applies to
   newly written documents; a fresh `docker compose up` (clean volume) is consistent. *(If preserving
   already-written data matters, the alternative is reading the legacy array form — documented but not
   chosen.)*
2. **Indexes.** The worker creates none today. `MongoIndexInitializer` (in QueryApi, idempotent
   `CreateMany`) adds the indexes in §5. Safe to run repeatedly; no data change.

> No change to ingestion logic, the RabbitMQ contract, the wire payload, or the documents' shape.

---

## 5. Storage model (as reused) + indexes

Database `logging` (from worker config). Collections written by the worker:

| Collection | Key fields used by queries |
|---|---|
| `http_events` | `ApiKey, Timestamp, Path, Method, StatusCode, DurationMs, TraceId, Headers, RequestBodyKey, ResponseBodyKey` |
| `exception_events` | `ApiKey, Timestamp, Type, Message, StackTrace, InnerException, TraceId, Path, Method` |
| `metrics_events` | `ApiKey, Timestamp, CpuProcessPercent, WorkingSetBytes, ManagedHeapBytes, Gen0/1/2Collections, ThreadPool*, RequestsPerSecond` |
| `health_events` | `ApiKey, Timestamp, Category, Status, Entries{status,description,exceptionMessage,data,duration}` |
| `http_rollups_minute`, `http_rollups_hour` | `AppId, Environment, Release, Route, Method, StatusClass, T, Count, H{bucket:count}, B, BN`: request counts and latency histograms per minute / hour |
| `sdk_drops` | `AppId, Timestamp, Dropped, Environment, Release, Host`: one per batch that reported events the SDK dropped (queue full) |
| `log_events` | `AppId, Timestamp, Level, Category, Message, MessageTemplate, EventId, EventName, Properties{}, ExceptionType, Exception, TraceId, SpanId`: the app's own `ILogger` entries |

**Retention.** Every telemetry document carries `ExpireAt` = its timestamp + the app's days for its
kind (HTTP + bodies + hourly rollups, exceptions, metrics + `sdk_drops`, health, logs; an exception issue uses its
`LastSeen`; minute rollups always 30 days), and a TTL index (`expireAfterSeconds: 0`) on `ExpireAt` in each collection removes it
then. "Unlimited" stores no `ExpireAt`. The app's retention lives on its `app_registry` document; new
apps start from the defaults in `platform_settings` (7 / 30 / 7 / 7 / 7 days). Changing an app's
retention queues a `retention-apply` job (`jobs` collection) that a worker runs: it recomputes
`ExpireAt` of everything the app stored and deletes expired search documents.

Elasticsearch has no per-document TTL. All apps share the `log-events` data stream, whose ILM policy
(`log-events`) only rolls it over daily or at 50 GB a primary shard and deletes nothing. Once a day
after 03:00 UTC one worker (claimed through `scheduled_runs`) deletes each app's search documents
older than its retention with `_delete_by_query` (unlimited kinds are skipped), then deletes older
backing indices left empty.

Bodies live in the Mongo `http_bodies` collection (`_id` = the http event id, `AppId`, `Timestamp`, `Request`, `Response`); list queries never touch it. ES index
`log-events` holds the flattened `LogSearchDocument` for full-text/grouping.

**Indexes created by the initializer**

```
http_events:       { ApiKey:1, Timestamp:-1 }
                   { ApiKey:1, TraceId:1 }
                   { ApiKey:1, Path:1, Method:1, Timestamp:-1 }   // endpoints view
exception_events:  { ApiKey:1, Timestamp:-1 }
                   { ApiKey:1, TraceId:1 }
                   { ApiKey:1, Type:1, Message:1 }                // grouping
metrics_events:    { ApiKey:1, Timestamp:-1 }
health_events:     { ApiKey:1, Timestamp:-1 }
http_rollups_*:    { AppId:1, T:1 }
sdk_drops:         { AppId:1, Timestamp:-1 }
log_events:        { AppId:1, Timestamp:-1 }
                   { AppId:1, TraceId:1 }
                   { AppId:1, Level:1, Timestamp:-1 }
                   { AppId:1, Category:1, Timestamp:-1 }
```

**Aggregation strategy.** Overview / endpoints / metrics-series / exception-groups are computed
on-demand with the Mongo aggregation pipeline: `$match` (ApiKey + time range) → `$group` with
`$percentile(p50/p95/p99, method:"approximate")` for latency, `$sum`/conditional `$sum` for status
classes, `$dateTrunc` for time bucketing. **Retention/rollups** are documented as the scale path: a
scheduled job writing `http_rollups_1m` (count, errors, latency percentiles per `appId,path,method,
minute`) + per-type TTL indexes on `Timestamp`. Not implemented in this pass unless requested.

---

## 6. Endpoint table

All routes are **operator-authenticated** unless noted. `{appId}` resolves via `AppRegistry`.
Common query params: `from`, `to` (UTC), `limit`, `cursor`. All responses are JSON, camelCase.

### Ingestion (already implemented — documented for completeness, unchanged)
| Method | Path | Auth | Success | Errors |
|---|---|---|---|---|
| POST | `/api/logs` | `X-Api-Key` | `202 Accepted` (publishes batch) | `401` invalid key, `400` unparseable body |
| GET | `/api/logs/config` | `X-Api-Key` | `{ version, logLevels:[{category, level}] }` with `ETag: "v<version>"`; `304` on a matching `If-None-Match` | `401` invalid key |
| POST | `/v1/traces` (nginx: `/ingest/v1/traces`) | `X-Api-Key` | OTLP/HTTP trace export, `application/x-protobuf` or OTLP JSON, gzip allowed: `200` with an empty `ExportTraceServiceResponse` | `401` invalid key, `415` other content types, `400` malformed body, `429`/`503` with `Retry-After` |

> Note: the prompt asks ingestion to return a `{accepted,rejected}` summary and skip malformed
> *individual* events. Today the ingest API validates the envelope and enqueues the whole batch
> (per-event leniency happens in the worker). Aligning the response to `{accepted,rejected}` is
> listed as an **optional ingestion enhancement** in §8, not part of the query-API build.

### Apps
| Method | Path | Query | Success `200` | Errors |
|---|---|---|---|---|
| GET | `/api/apps` | — | `[{ appId, name, registered, lastSeenAt, currentHealth }]` | `401` |
| POST | `/api/apps` | `{ name, env? }` | `201 { appId, name, env, apiKey }` (key returned once; persisted to `app_registry`, valid for ingestion immediately) | `400`, `401` |

| DELETE | `/api/apps/{appId}?confirm=<name>` | — (admin) | `202` + the `app-delete` job: every key is revoked at once (`app-deleted` event), the app turns `deleting` (listed with the job's progress, no longer readable), then a worker deletes its telemetry, search documents, own alert rules and state, alert history, and finally the app | `400` name does not match, `404` |
| GET | `/api/apps/{appId}/log-levels` | — | `{ version, isDefault, rules:[{category, level}] }` | `404` |
| PUT | `/api/apps/{appId}/log-levels` | `{ rules:[{category, level}] }` (admin) | same as GET, `version` raised | `400` bad category/level/duplicate, `404` |
| DELETE | `/api/apps/{appId}/log-levels` | — (admin) | back to the defaults, `version` raised | `404` |
| GET | `/api/apps/{appId}/search-settings` | — | `{ includeBodies }` (default `true`) | `404` |
| PUT | `/api/apps/{appId}/search-settings` | `{ includeBodies }` (admin) | same as GET; off: bodies of requests stored from now on are not written to the search index (still stored in `http_bodies` and shown in the request's details) | `400`, `404` |

| GET | `/api/apps/{appId}/retention` | — | `{ retention:{http,exceptions,metrics,health,logs}, job }` (days, `null` = unlimited; `job` = the latest retention-apply job of the last hour) | `404` |
| PUT | `/api/apps/{appId}/retention` | `{ http,exceptions,metrics,health,logs }` (admin) | same; a change queues a job and publishes `settings-changed` | `400` days outside 1–3650, `404` |
| GET | `/api/settings/retention-defaults` | — | `{ http,exceptions,metrics,health,logs }` | — |
| PUT | `/api/settings/retention-defaults` | same (admin) | the saved defaults | `400` |
| GET | `/api/jobs/{jobId}` | — | `{ id,type,appId,status,stepsDone,stepsTotal,currentStep,error,createdAt,finishedAt }` | `404` |

`POST /api/apps` takes an optional `retention`; without it the app gets the current defaults.

Log-level rules decide which of the app's `ILogger` entries the SDK sends: the longest matching
category prefix wins, the empty category is the default, `None` sends nothing. Defaults:
Information, Warning for `Microsoft.*` and `System.*`. A change publishes `settings-changed` on the
`app-registry` exchange so the ingest API serves it at once; the SDK reads `/api/logs/config` every 60 s.

`currentHealth` = status of the latest `health_events` doc for the app; `lastSeenAt` = max
`Timestamp` seen across collections (cheap via the `(ApiKey,Timestamp)` index).

### Overview
| Method | Path | Query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/overview` | `from,to` | see below |

```jsonc
{
  "appId": "…", "from": "…", "to": "…",
  "http": { "count": 1234, "rpsLastMinute": 0.5, "rpsPeak": 2.1,
            "errorRate5xx": 0.012, "errorRate4xx": 0.05,
            "latencyMs": { "p50": 12, "p95": 88, "p99": 210 },
            "statusClasses": { "2xx": 1100, "3xx": 20, "4xx": 90, "5xx": 24 } },
  "health": { "status": "Healthy", "asOf": "…" },
  "resources": { "cpuPercentAvg": 3.1, "cpuPercentMax": 41.0,
                 "workingSetBytesAvg": 1.0e8, "workingSetBytesMax": 1.4e8 },
  // Events the SDK dropped in the range (its queue was full); null when none.
  "dropped": { "count": 312, "lastAt": "…" }
}
```
Errors: `400` bad range, `401`, `404` unknown app, `503` storage.

### HTTP requests
| Method | Path | Query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/http` | `from,to,path,route,method,status,minDuration,user,tag,limit,cursor` (`user` = id or email set with `IMetriquee.SetUser`, `tag` = `key:value`) | `{ items:[HttpListItem], nextCursor }` |
| GET | `/api/apps/{appId}/http/series` | `from,to,step,route,method` | `{ step, points:[{ t, count, errors4xx, errors5xx, p50, p95, p99 }] }` |
| GET | `/api/apps/{appId}/http/{eventId}` | — | `HttpDetail` (incl. headers + request/response bodies read from `http_bodies`) |
| GET | `/api/apps/{appId}/endpoints` | `from,to` | `[{ route, method, count, statusClasses, clientErrorPct, serverErrorPct, latencyMs{p50,p95,p99}, activeRps, avgResponseBytes }]` (`activeRps`: requests per second averaged over the minutes that had requests) |

- `HttpListItem`: `{ id, timestamp, path, route, method, statusCode, durationMs, traceId }`.
- `route` is what Endpoints groups by: the route template the SDK sent with the raw path
  (`/orders/{id}`), or, when no routed endpoint handled the request, the path with id-like segments
  (numbers, GUIDs, hex of 16+ characters) replaced by `{id}` (`Metriquee.Shared.Contracts.Routes`). The
  `route` filter is exact; the `path` filter matches the start of the raw path.
- `HttpDetail`: list item + `headers`, `requestSizeBytes`, `responseSizeBytes`, `requestBody`,
  `responseBody` (bodies `null` when the event has no `http_bodies` document), and per side
  `requestBodyStatus` / `responseBodyStatus` (`full`, `truncated`, `binary`, `too_large`,
  `unmaskable`; `null` from older SDKs) and `requestContentType` / `responseContentType`. The size
  fields are the real body sizes the SDK counted, also when the body itself was cut or not sent.
- `status` filter accepts an exact code (`503`) or a class (`5xx`). `eventId` is the Mongo `_id`.
- `durationMs` and latencies are milliseconds with 0.1 ms precision.
- Request statistics (`/overview`, `/endpoints`, `/http/series`) over more than an hour are read from
  rollups: `http_rollups_minute` (up to 2 days back within the last 30 days, or a step under 1 h) and
  `http_rollups_hour` (beyond). Each rollup holds a count and a log-scale latency histogram (15 % buckets)
  per app, environment, release, route, method, status class and minute or hour; the worker adds a
  request to both when it first stores it. Percentiles read from rollups are within about 7 % of the
  exact value. Minute rollups are kept 30 days, hourly ones as long as the app keeps requests; app
  deletion and retention changes cover them like the other telemetry collections.
- Series (`/http/series`, `/metrics`) have a point for every `step` bucket of the range (`step` as for
  metrics; at most 2000 points, a smaller step is `400`). In a bucket with no requests `count` is `0`
  and `p50`/`p95`/`p99` are `null`: no data, drawn as a gap rather than a latency of 0. Metric values
  are `null` in buckets without metrics.
- Errors: `400`, `401`, `404` (unknown app or eventId), `503`.

### Exceptions (Sentry-style groups)
| Method | Path | Query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/exceptions` | `from,to,type,path,limit,cursor` | `{ items:[ExceptionGroup], nextCursor }` |
| GET | `/api/apps/{appId}/exceptions/{groupId}` | `from,to,limit,cursor` | `{ group, occurrences:[…], nextCursor }` |

- `groupId` is the issue key: 32 hex characters, a hash of the app and the exception's fingerprint
  (`Metriquee.Shared.Exceptions.ExceptionFingerprint`). The fingerprint is the exception type plus the
  first 5 frames of the app's own code (method names only: no file, line or arguments; System.*,
  Microsoft.* and SDK frames skipped, all frames used when there is no app frame). Only an exception
  without a stack trace is told apart by its message, with numbers, GUIDs and quoted text replaced by
  `{…}`. For a batch with `sdk.language = "javascript"` the frames are "function file" (the file and its folder,
  no line or absolute path); `node_modules`, Node.js and built-in frames are skipped, and the normalized
  message is added unless the topmost app frame is a named function. The worker stores the key on each occurrence (`IssueKey`) and as the `_id` of its
  `exception_issues` row.
- `ExceptionGroup`: `{ groupId, type, message, count, firstSeen, lastSeen, affectedEndpoints:[{route,method}] }`;
  `type` and `message` are the latest occurrence's (messages may differ within a group).
- Group detail `occurrences`: recent `exception_events` with full `stackTrace` + recursive
  `innerException` chain + `traceId`.
- Errors: `400`, `401`, `404` (unknown app; malformed `groupId`), `503`.

### Trace correlation
| Method | Path | Success `200` |
|---|---|---|
| GET | `/api/apps/{appId}/traces/{traceId}` | `{ traceId, httpEvents:[HttpListItem], exceptions:[ExceptionOccurrence], spans:[SpanView] }` |

Joins `http_events`, `exception_events` and `spans` on `TraceId`. `404` if none has the trace. `spans` (at most
2000, by start time) are the OpenTelemetry spans received over OTLP: `{ spanId, parentSpanId, name, kind, start,
durationMs, status, statusMessage, service, scope, environment, release, host, attributes, events }`. The
dashboard draws them as a waterfall. Spans are stored in `spans` under the app's **requests** retention, with an
`_id` from the app, trace and span ids, so an exporter's retry stores a span once.

### Logs
| Method | Path | Query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/logs` | `from,to,level,minLevel,category,q,traceId,prop,env,release,limit,cursor` | `{ items:[LogEntry], nextCursor }` |
| GET | `/api/apps/{appId}/logs/categories` | `from,to` | `[string]` (distinct categories, at most 500) |

- Newest first, keyset cursor. `level` is an exact comma list (`Warning,Error`); `minLevel` keeps
  that level and above. `category` is a prefix on whole segments (`Microsoft.AspNetCore`), `q` is a
  case-insensitive substring of the message or exception, `prop` (repeatable) is `name=value`
  on a structured property.
- Log entries are also indexed in ES (`eventType: "log"`, with `level` and `category`), so Search finds them.

### Full-text search (Elasticsearch)
| Method | Path | Query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/search` | `q,type,minLevel,path,method,status,traceId,from,to,env,release,limit,cursor` | `{ items:[SearchHit], nextCursor }` |

- Reads the worker-built `log-events` index, **hard-scoped** to the resolved app's `ApiKey` (term
  filter applied server-side — an operator can never read another app's data).
- `type` is a comma list of `http`, `exception`, `log`, `health` (all when absent); `minLevel` keeps log hits of that level and above and does not affect other kinds. The dashboard's default is `http,exception,log` with `minLevel=Warning`. Metrics are not indexed, and health only when a category's status (or one of its checks' status) changes.
- `q` is full-text over `SearchText` (`match`, with `<em>` highlights); the rest are exact filters.
  Exact-match terms and the sort tiebreaker target the `.keyword` sub-field, which exists under both
  dynamic mapping and the worker's `log-events` index template — so search works with or without the
  template (no reindex needed).
- Sort: `Timestamp` desc, `Id.keyword` desc. Paging: ES `search_after` on `[Timestamp, Id]`, encoded
  as an opaque base64url cursor to match the rest of the API.
- `SearchHit`: `{ id, timestamp, eventType, traceId, path, method, statusCode, durationMs,
  exceptionType?, exceptionMessage?, environment?, release?, host?, highlights[] }`.
- Errors: `400` (bad `status`, `type` or `minLevel`), `401`, `404` (unknown app), `503` (ES transport/cluster failure). A
  not-yet-created index is treated as **no results**, not an error.

### Metrics series
| Method | Path | Query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/metrics` | `from,to,series,step` | `{ step, series: { cpu:[{t,v}], memory:[…], gc:[…], threadpool:[…], eventloop:[…], rps:[…] } }` |

`series` = comma list from `cpu,memory,gc,threadpool,eventloop,rps` (default all). `step` = bucket size
(`1m`,`5m`,`1h`; default auto from range). `$dateTrunc` buckets; avg (cpu/mem/rps). `gc` gives `gcGen0`, `gcGen1`, `gcGen2` as collections **per minute**: the growth of each process's (environment + host) collection count since its previous bucket (within the bucket for its first one or after a restart), summed over processes. `eventloop` gives `eventLoopDelay` (average) and `eventLoopDelayP99` (highest), in ms. `gc` and `threadpool` come from the .NET SDK, `eventloop` from the Node.js one; all their points are null for an app that does not send them.
Errors: `400` (bad series/step), `401`, `404`, `503`.

### Health timeline
| Method | Path | Query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/health` | `from,to,limit,cursor` | `{ current:{status,asOf,entries}, timeline:[{ timestamp, category, status }], nextCursor }` |

`current` = latest `health_events` doc (per category merged) incl. its `entries`. Errors as above.

### Export (CSV / JSON)
| Method | Path | Query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/http/export` | `format=csv\|json` + the `/http` list filters | file `requests-{app}-{time}.csv/json` |
| GET | `/api/apps/{appId}/exceptions/export` | `format` + the `/exceptions` list filters | file `exceptions-…` |
| GET | `/api/apps/{appId}/logs/export` | `format` + the `/logs` list filters | file `logs-…` |

Same rows and order as the lists, streamed in pages of 1000 and capped at 100,000 rows. Every role may export
what it can read (API tokens too). CSV is UTF-8 with a byte-order mark and CRLF rows; nested values are JSON,
and a cell starting with `=`, `+`, `-`, `@` (other than a number) gets a leading `'` so spreadsheets do not run it.

### Uptime checks and SLOs (per app; reads for everyone, changes for admins)
| Method | Path | Body / query | Success `200` |
|---|---|---|---|
| GET | `/api/apps/{appId}/uptime` | | `[UptimeCheckView]`: settings, `status` (pending/up/down), last run, `certExpiresAt`, `uptime24h/7d/30d` |
| POST / PUT | `/api/apps/{appId}/uptime[/{id}]` | `{ name, url, method: GET\|HEAD, intervalSeconds: 60–300, timeoutSeconds: 1–30, expectedStatusMin/Max, keyword?, maxLatencyMs?, enabled }` | `UptimeCheckView` |
| DELETE | `/api/apps/{appId}/uptime/{id}` | | `204` (runs and outages go too) |
| GET | `/api/apps/{appId}/uptime/{id}/history` | `hours` (1–720, default 24) | `{ runs:[{ at, up, statusCode, latencyMs, error }], outages:[{ startedAt, endedAt?, reason }] }` |
| GET | `/api/apps/{appId}/slos[/{id}]` | | `[SloView]` / `SloView` with `series` (budget left after each hour) |
| POST / PUT | `/api/apps/{appId}/slos[/{id}]` | `{ name, kind: availability\|latency, objectivePercent, latencyMs?, windowDays: 7\|14\|28\|30, route?, method?, environment? }` | `SloView` |
| DELETE | `/api/apps/{appId}/slos/{id}` | | `204` |

The worker runs the checks (`uptime_checks`; due ones are claimed, so several replicas share them), retries a
failed run once after 5 s, stores each run (`uptime_results`) and outage (`uptime_outages`) under the app's
**health** retention, and fires the app's `uptime-down` and `tls-expiring` (threshold: days) rules. SLOs are
computed from the minute rollups (30 days), weighted like every count: availability = share of non-5xx, latency
= share at or under `latencyMs` by rollup bucket (within about 7 %). Budget left = 1 − bad share / allowed
share; burn rate = bad share / allowed share. The `slo-burn` rule (threshold: burn rate, e.g. 14.4) fires when
both the last hour and the last 5 minutes burn that fast.

### Ingest API self-health (unauthenticated)
| Method | Path | Success |
|---|---|---|
| GET | `/health/live` | `200` while the process answers (liveness, the container healthcheck) |
| GET | `/health/ready` | `200` when MongoDB, Elasticsearch and RabbitMQ are reachable, else `503`, with one line per check (readiness) |

### Admin (documented; minimal/stubbed)
| Method | Path | Auth | Notes |
|---|---|---|---|
| GET | `/api/connection` | operator | `{ ingestUrl, connectionStringFormat, configKey }`: where apps send (`Ingest__BaseUrl`, else the address the browser used + `/ingest`), the connection string with `<api-key>` where the key goes, and the SDK setting it belongs in. |
| GET | `/api/storage` | operator | `{ defaults, apps:[{ appId, name, env, retention, mongoDocs, mongoBytes, searchDocs, searchBytes, job }], totals, searchAvailable }`: Mongo counts are exact per app, sizes are count × the collection's average document size; search counts come from a terms aggregation on `appId`. Elasticsearch down → `searchAvailable: false`. |
| GET | `/api/admin/apps` | operator | Lists registered apps + `appId` (no raw keys). App *creation* is `POST /api/apps`; key revocation/rotation stays in the control plane (out of scope). |

### System (the platform itself)
| Method | Path | Auth | Query | Success `200` |
|---|---|---|---|---|
| GET | `/api/system/status` | superadmin | | `SystemStatus` (below) |
| GET | `/api/system/logs` | superadmin | `from,to,service,minLevel,q,limit,cursor` | `{ items:[SystemLogEntry], nextCursor }` |
| GET | `/api/system/audit` | superadmin | `from,to,actor,action,target,limit,cursor` | `{ items:[AuditEntry], nextCursor }` |
| POST | `/api/client-errors` | operator | body `{ message, name?, stack?, componentStack?, path?, release? }` | `202`; `429` over 20 a minute |
| GET | `/api/system/audit/actions` | superadmin | | `[string]` |
| GET | `/api/system/dead-letters` | admin | | `[{ queue, source, messages }]`; `503` without RabbitMQ |
| POST | `/api/system/dead-letters/{queue}/requeue` | admin | | `{ requeued }` |

- `/api/system/status`: `{ checkedAt, status, problems:[{ key, component, status, message }], services:[{ name,
  status, instances:[{ instance, status, latencyMs, version, uptimeSeconds, cpuPercent, memoryBytes,
  lastProcessedAt, failingChecks, message }] }], mongo, elasticsearch, rabbitMq, jobs, host:{ status, now,
  history } }`. Levels are `ok`, `warning`, `critical`, `unknown`. Checks run in parallel (2 s each), the result
  is cached 10 s. The same JSON is served without sign-in at `/status/system` on the internal port 9090 for the
  worker's platform alerts, and every service answers `/status` there with its own version, uptime, CPU and memory.
- `/api/system/logs` reads `system_logs`: the entries ingest-api, query-api and worker-service write
  about themselves, and the errors the dashboard reports (service `dashboard`), all with a 7-day TTL. Newest
  first, keyset cursor; `service` is one of those four (else `400`),
  `minLevel` keeps that level and above, `q` is a case-insensitive substring of the message, category or
  exception. `SystemLogEntry`: `{ id, timestamp, service, instance, level, category, message,
  exceptionType?, exception?, eventId?, traceId? }`.
- `POST /api/client-errors`: a page or chart that failed to draw in an operator's browser (the dashboard's error
  boundaries send it). Stored as an `Error` entry of service `dashboard`: instance is the operator's email,
  category the page path, `exception` the error, its stack and the React component stack (clipped to 16 000
  characters each). Any signed-in operator may send; at most 20 a minute per operator (per replica).
- `/api/system/audit` reads `audit_log`: who did what, kept one year (TTL). Recorded: sign-ins (with failures and
  their reason), sign-outs, registration, invite accept, password reset and change, session revokes, user invites,
  role changes, (de/re)activation and deletion, app create/delete, key create/revoke, retention changes (per app and
  defaults) and alert-channel secret reveals. The range may span 366 days; `actor` is an exact email, `action` a
  full name (`user.role_changed`) or a group (`user`), `target` exact. `AuditEntry`: `{ id, at, action, actor?,
  target?, details?, ip?, userAgent? }`. A failed write is logged and never fails the request.

---

## 7. Tests (matching prompt deliverable #4)

Integration tests (Testcontainers Mongo, or a Mongo fixture) + WebApplicationFactory:
1. **Ingestion round-trip** — POST a real `BatchPayload` (camelCase) to the ingest API test host, run
   the worker mapping, assert documents land in Mongo and the health `Data` (JsonElement) path
   persists. *(Reuses/validates the existing pipeline.)*
2. **Malformed event leniency** — a batch with one bad event still persists the good ones.
3. **Operator auth** — query route without/with bad bearer token → `401`; valid → `200`.
4. **Endpoints aggregation** — seed http_events, assert per-path count/error%/percentiles.
5. **Trace correlation** — seed an http + exception sharing a `traceId`, assert the join.

Unit tests: cursor encode/decode, `appId` resolution, `status`-class filter parsing, `step` parsing.

---

## 8. Out of scope / optional follow-ups (not built unless requested)
- Rollup collections + TTL retention jobs (documented in §5; on-demand agg used now).
- Ingestion `{accepted,rejected}` summary + per-event skip *at the ingest API* (worker already skips).
- API-key **hashing at rest** / `appId`-on-events migration (kept consistent with existing #3/#7).
- ES-backed full-text `search` endpoint (Mongo covers the required query shapes; ES optional).
- Body encryption at rest (disk-level encryption recommended; not implemented).

---

## 9. Build order (once confirmed)
1. Scaffold `Metriquee.QueryApi` + sln/compose/nginx wiring.
2. Mongo/ES modules + serializer alignment + index initializer + operator auth + `AppRegistry`.
3. `GET /api/apps`, `overview`, `http` list/detail, `endpoints`.
4. `exceptions` groups/detail, `traces`, `metrics`, `health`, self-health.
5. Tests + README + OpenAPI; `dotnet build` + `docker compose build` verification.
