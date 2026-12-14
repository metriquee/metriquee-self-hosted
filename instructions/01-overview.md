# 01 — Overview

**Metriquee** is a self-hosted application-telemetry platform. Instrumented applications send batched
telemetry — HTTP requests, exceptions, runtime metrics, and health — to an ingestion pipeline that
persists and indexes it, and operators read it back through a dashboard.

## What it does (implemented today)

| Area | Capability |
|---|---|
| **Request monitoring** | Per-request path / method / status / duration, request & response body capture (with header + JSON field masking), endpoint aggregation, overview KPIs. |
| **Error tracking** | Exception capture and grouping, plus a full issue workflow — assign, resolve, ignore / snooze, comments, and **regression detection** (a resolved issue reopens when it recurs in a new release). |
| **Metrics** | Runtime metrics: CPU, working set, managed heap, GC gen0/1/2 counts, thread-pool stats, requests/sec. |
| **Health** | Pluggable custom health checks (`IMetriqueeChecker`) with a worst-of rollup status per app. |
| **Uptime & SLOs** | Per-app uptime checks from the server (status, keyword, latency, TLS expiry, uptime %, outages) and SLOs over the app's own requests (availability or latency, error budget chart, fast-burn alert). |
| **Search** | Elasticsearch full-text + filtered search over log events, with highlights. |
| **Tracing** | OpenTelemetry spans over OTLP (from the .NET SDK or any official OTel SDK), shown as a waterfall with the requests and exceptions of the same W3C `traceId`. |
| **Tagging** | `environment` / `release` / `host` carried end-to-end and filterable across every view. |
| **Alerting** | Telegram + generic webhook channels, threshold and event-driven rules, cooldown, recovery notifications, history, and per-channel test send. |
| **Multi-app** | App registry with per-app ingest keys and ready-to-paste connection strings. |
| **Platform** | Operator login (email/password sessions), read-only Query API, self-hosted `docker compose` stack with a guided installer. |

## The three pieces

1. **Agent** — [`Packages/metriquee-netcore`](../../Packages/metriquee-netcore) (a **separate** repo,
   checked out alongside this one). A .NET library apps embed; it batches telemetry and ships it to the
   ingest API authenticated with an `X-Api-Key`.
2. **Infrastructure** — [`../infrastructure/`](../infrastructure). The server side: a thin/fast
   ingest API, an async worker, a read-only query API, the backing stores, and the compose stack.
3. **Dashboard (front)** — [`../front/`](../front). The React SPA operators use to view everything,
   talking to the Query API with a bearer session token.

**This monorepo contains pieces 2 and 3.** Piece 1 (the agent) is versioned in its own repository.

## Two credentials, by design

- **Ingestion** uses `X-Api-Key` — the app's ingest key, minted by **Register app**. No keys in config.
- **Query / dashboard** uses the httpOnly `mq_session` cookie — operators register / sign in
  with email + password.

See [06 — Conventions](06-conventions.md) for the full auth model.
