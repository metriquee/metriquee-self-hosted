# 06 — Conventions

Conventions worth knowing before you change code. Authoritative detail:
[`../infrastructure/structure.md`](../infrastructure/structure.md) and
[`../infrastructure/README.md`](../infrastructure/README.md).

## Authentication — two independent credentials

- **Ingestion** → `X-Api-Key` (the app's ingest key), created via **Register app** and stored in the
  Mongo `app_registry`. No keys in config. The ingest API keeps every key in memory: it loads them at
  startup, and the query API announces each app create/delete on the RabbitMQ `app-registry` exchange,
  so a new key works and a deleted one stops working at once (a full reload every 5 minutes covers a
  missed event).
- **Query / dashboard** → the httpOnly `mq_session` cookie. Operators sign in with email +
  password or OpenID Connect single sign-on; accounts live in Mongo (passwords PBKDF2-hashed). No auth
  secrets in config. Only the first account can self-register (it becomes the superadmin); after that
  people join by invite link unless `OperatorAuth__AllowRegistration=true`. Roles: viewer (reads),
  admin (changes apps, alerts and issues), superadmin (users, single sign-on, system pages). Scripts
  use a personal API token (`Authorization: Bearer`), read-only or with the owner's role.
- Apps are addressed by a fixed, **non-secret** `appId` (a GUID given at registration). An app may have
  several ingest keys, stored as SHA-256 hashes; a raw key is shown once and never appears in URLs.

## Backend (.NET)

- **.NET 10**, minimal APIs. `Microsoft.NET.Sdk.Web` for ingest/query, `.Worker` for the worker.
- **BSON field names are PascalCase** (no camelCase convention registered). `DateTimeOffset` is stored
  as a native BSON UTC date, registered identically on the write and read sides.
- **RabbitMQ**: durable fanout exchanges (`batch-log-received`, `alerts`) feeding quorum queues
  (`batch-logs`, `alert-deliveries`) with `x-delivery-limit` 5 and dead-letter queues (`batch-logs.dlq`,
  `alerts.dlq`). Persistent messages stamped with a `MessageId`, published with confirms. The worker
  acks manually; a failure is a nack with requeue, and the broker dead-letters after the limit.
- **Read/write split**: ingest API + worker share contracts via `Metriquee.Shared`; the Query API keeps
  its **own** read models on purpose, coupled only by BSON field names + the `DateTimeOffset`
  representation.
- **Config**: everything is env-overridable (`Section__Key` / `Section__Key__0`); committed
  `appsettings.json` hold **no credentials**; passwords come only from `.env` (no defaults anywhere).
- **Extensibility**: a new alert channel is one `INotificationProvider` class + a DI registration in
  `Metriquee.Shared/Alerting`; a custom health check implements `IMetriqueeChecker`.

## Frontend (dashboard)

- **React + TypeScript + Vite** SPA over the Query API.
- API access is centralized in [`../front/src/lib/api.ts`](../front/src/lib/api.ts); auth/session in
  `src/lib/auth.ts`; server-state via a query client (`src/lib/queryClient.ts`, `hooks.ts`).
- The session lives in an httpOnly, SameSite=Strict cookie (Secure over HTTPS); page scripts never see
  it. A session ends after 24 hours idle and 7 days at most. Writes whose `Origin` names another host
  are refused.
- The top bar's **environment** and **release** pickers are global filters that scope Overview, HTTP,
  Endpoints, Exceptions, Metrics, and Health; they appear only for apps whose agent reports those tags.
- The Query API base is always the dashboard's own origin — nginx proxies `/api/` in the image, Vite
  proxies it in dev. No API host is baked into the bundle, so one image serves any address.

## Tagging

`environment` / `release` / `host` are carried end-to-end from the agent and are filterable across
every view. Regression detection keys off `release` (a resolved issue reopens when it recurs in a new
release).
