# 05 — Deployment

## Distribution model

The four Metriquee services ship as **prebuilt multi-arch images on GHCR**, built once per release by
[`.github/workflows/release.yml`](../.github/workflows/release.yml):

| Service | Image | Build context |
|---|---|---|
| Ingest API | `ghcr.io/metriquee/ingest-api` | `infrastructure/`, `Metriquee.IngestApi/Dockerfile` |
| Worker | `ghcr.io/metriquee/worker-service` | `infrastructure/`, `Metriquee.WorkerService/Dockerfile` |
| Query API | `ghcr.io/metriquee/query-api` | `infrastructure/`, `Metriquee.QueryApi/Dockerfile` |
| Dashboard | `ghcr.io/metriquee/dashboard` | `front/`, `front/Dockerfile` |

A host therefore needs Docker and nothing else — no .NET SDK, no Node, no source checkout, no `git`.
That was a deliberate change: building on the target machine pulled a ~1.7 GB .NET SDK image the user
never needed again, took 5–15 minutes, OOM'd small VPSes when it ran alongside Elasticsearch, and
produced an install with no version identity to support or roll back.

Both platforms (`linux/amd64`, `linux/arm64`) are built on native runners and merged into one
manifest, so the same tag works on x86 servers, Graviton/Ampere instances, and Apple Silicon.

### Versioning

Tags per release: `1.2.3` · `1.2` · `1` · `latest` · `sha-<commit>`. Pre-releases (`1.2.3-rc.1`) get
only the exact version and the sha tag — they never move `latest` or the floating tags.

`METRIQUEE_VERSION` in `.env` selects the tag; `METRIQUEE_IMAGE_NAMESPACE` selects the registry
namespace (point it at an internal mirror or your own fork's packages).

### Knowing what you're running

The Query API reports its own build at `GET /api/version` (operator-authenticated), and the dashboard
shows it in the sidebar footer and on **Settings → Build**. Quote that in bug reports.

The version is baked into the image at build time (`ARG APP_VERSION` / `GIT_SHA`), not read from
`.env` — so it stays truthful even if someone edits `METRIQUEE_VERSION` without pulling. A build from
source reports `0.0.0-dev` ("Unreleased build" in the UI) rather than claiming a release number. Every
image also carries the same values as env vars for `docker exec <service> env | grep METRIQUEE` and as
OCI labels for `docker inspect`.

### Verifying provenance

Each published manifest carries a signed, GitHub-issued build provenance attestation:

```bash
gh attestation verify oci://ghcr.io/metriquee/query-api:1.2.3 --owner metriquee
```

## Guided installer (recommended)

The installer checks for Docker, downloads the compose files of its release, asks a few questions (production vs development, credentials, ports), writes a `.env`, pulls the
images, and starts the stack.

**Linux / macOS**
```bash
curl -fsSL https://github.com/metriquee/metriquee-self-hosted/releases/latest/download/install.sh | bash
```

**Windows (PowerShell)**
```powershell
irm https://github.com/metriquee/metriquee-self-hosted/releases/latest/download/install.ps1 | iex
```

A given release: `https://github.com/metriquee/metriquee-self-hosted/releases/download/v1.2.3/install.sh`
(or `install.ps1`). The installers attached to a release install that release's images, never the
floating `latest` tag. To check a download, fetch `SHA256SUMS` from the same release and run
`sha256sum -c SHA256SUMS --ignore-missing`.

Environment overrides, both scripts:

| Variable | Effect |
|---|---|
| `METRIQUEE_VERSION` | Install another release than the script's own (e.g. `1.2.3`). |
| `METRIQUEE_DIR` | Install directory. Default `./metriquee`. |
| `METRIQUEE_BUILD=1` | Build from source instead of pulling. Requires a full checkout; run from `infrastructure/`. |

Re-running the installer in an existing install offers to keep the current `.env`. If you keep it, the
version it pins wins — the installer says so rather than rewriting it behind your back.

If the GitHub API is unreachable the installer falls back to the `latest` tag and warns; pass
`METRIQUEE_VERSION` to avoid that.

## Manual

No clone needed — the compose file and a `.env` are the whole deployment:

```bash
mkdir metriquee && cd metriquee
curl -fsSLO https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/docker-compose.yml
curl -fsSL -o .env https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/.env.example
# edit .env: set METRIQUEE_VERSION and every *_PASSWORD
docker compose up -d
```

Set every `*_PASSWORD` in `.env` (they are empty in `.env.example`; there are no default passwords
and `docker compose` refuses to start while one is missing). `openssl rand -hex 16` gives a good
URL-safe value.

For the dev overlay also fetch `docker-compose.dev.yml`.

Each GitHub release also attaches `metriquee-<version>.tar.gz` containing the compose files,
`.env.example`, and both installers, pinned to that version — useful for air-gapped installs
alongside `docker save` of the four images.

## Upgrading and rolling back

```bash
# edit METRIQUEE_VERSION in .env, then:
docker compose pull && docker compose up -d
```

Rollback is the same operation with an older version. Data lives in the named volumes
(`mongo_data`, `elasticsearch_data`, `rabbitmq_data`) and is untouched by either.

> Downgrading across a release that changed a Mongo/Elasticsearch schema is not automatically safe —
> check the release notes before rolling back over a migration.

## Production vs development

The stack is split into compose files so production users only run the core platform:

| File | Contents |
|---|---|
| `docker-compose.yml` | **Production** — Elasticsearch, RabbitMQ, MongoDB, ingest/worker/query APIs, dashboard. |
| `docker-compose.dev.yml` | **Dev/admin overlay** — direct API ports (5000/5001), storage ports, Kibana, mongo-express, Nginx Proxy Manager. |
| `docker-compose.build.yml` | **Build overlay** — replaces the four published images with local builds. |

```bash
# Production
docker compose up -d

# Development (core + admin tools)
docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d
```

## One port, and HTTPS in front of it

A Metriquee install publishes **one port, `METRIQUEE_PORT` (default `8380`)**. The dashboard
container's nginx routes it:

| Path | Goes to |
|---|---|
| `/` | the dashboard (static SPA) |
| `/api/` | the Query API |
| `/ingest/` | the ingest API, with the `/ingest` prefix stripped |

Connection strings handed to apps therefore look like `http(s)://<key>@<host>:<port>/ingest`. The
Query API builds them from the address the operator opened the dashboard on, so they are right for
whatever host you use. Set `INGEST_BASE_URL` only when apps must reach ingest somewhere else.

That port speaks **plain HTTP**. Session cookies and ingest keys cross the network in clear text, so
anything beyond a trusted LAN needs TLS in front. Point your reverse proxy at `METRIQUEE_PORT` and
pass the original host and scheme along; Metriquee marks its session cookie `Secure` and turns on HSTS
when the request arrived over HTTPS.

**Trusted proxies.** Metriquee believes `X-Forwarded-For/-Proto/-Host` only from the Docker network
its services share, which includes that network's gateway, the address connections from the host
itself arrive from. So a proxy running as a container on that network, or on the same host, needs
nothing else. A proxy on another machine must be listed in `.env`:

```bash
TRUSTED_PROXIES=10.0.0.5            # IPs or CIDRs, comma-separated
```

Bind the published port to loopback (or firewall it) so clients cannot skip the proxy:
`METRIQUEE_PORT=127.0.0.1:8380`.

### Caddy

Caddy fetches and renews the certificate itself:

```caddyfile
metriquee.example.com {
    reverse_proxy 127.0.0.1:8380
}
```

Caddy sends `X-Forwarded-For/-Proto/-Host` by default.

### nginx

```nginx
server {
    listen 443 ssl;
    http2 on;
    server_name metriquee.example.com;

    ssl_certificate     /etc/letsencrypt/live/metriquee.example.com/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/metriquee.example.com/privkey.pem;

    client_max_body_size 10m;   # one ingest batch

    location / {
        proxy_pass http://127.0.0.1:8380;
        proxy_set_header Host              $host;
        proxy_set_header X-Forwarded-Host  $host;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-For   $proxy_add_x_forwarded_for;
    }
}

server {
    listen 80;
    server_name metriquee.example.com;
    return 301 https://$host$request_uri;
}
```

### Traefik

With Traefik running as a container attached to Metriquee's network (`metriquee-platform_metriquee-net`),
label the dashboard service in a `docker-compose.override.yml` next to `docker-compose.yml`:

```yaml
services:
  dashboard:
    labels:
      - traefik.enable=true
      - traefik.http.routers.metriquee.rule=Host(`metriquee.example.com`)
      - traefik.http.routers.metriquee.entrypoints=websecure
      - traefik.http.routers.metriquee.tls.certresolver=letsencrypt
      - traefik.http.services.metriquee.loadbalancer.server.port=8080
```

Traefik sets the forwarded headers itself, and because it shares the Docker network no
`TRUSTED_PROXIES` entry is needed.

## Single sign-on (OpenID Connect)

A superadmin can let people sign in with one OpenID Connect provider (Google, Microsoft Entra, Keycloak,
Authentik…) under **Settings → Single sign-on**. SAML is not supported.

1. At the provider, create a web application (confidential client) and register the redirect URI the card
   shows: `https://<your Metriquee address>/api/auth/sso/callback`. It is built from the address the request
   arrived on, so set up HTTPS in front first (see above) and open Settings through that address.
2. In the card, enter the issuer URL (Google: `https://accounts.google.com`; Entra:
   `https://login.microsoftonline.com/<tenant id>/v2.0`; Keycloak: `https://<host>/realms/<realm>`), the client
   ID and the client secret. Saving checks the provider's discovery document; the secret is stored encrypted
   with `SECRETS_ENCRYPTION_KEY`.
3. Choose who may join on first sign-in: **only invited emails** (the invite's role; invite them under Users as
   usual) or **anyone the provider signs in, as a viewer**, limited to the email domains you list. Without a
   domain list, any account at the provider can join, which for Google means anyone.
4. Optionally keep password sign-in for **superadmins only**, the fallback when the provider is unavailable.

Accounts are matched by email; providers that report `email_verified` must have verified it. The flow is the
authorization code flow with PKCE, and the sign-in is recorded in the audit log with method `sso`.

## Traces from OpenTelemetry (OTLP)

The ingest endpoint also takes OpenTelemetry traces over OTLP/HTTP, so any official OpenTelemetry SDK or
the OpenTelemetry Collector can send spans to an app. The .NET SDK does this by itself (`opts.Tracing`).
For anything else, point the OTLP trace exporter at `https://<your host>/ingest/v1/traces` and send the
app's ingest key as a header:

```bash
OTEL_EXPORTER_OTLP_TRACES_ENDPOINT=https://metriquee.example.com/ingest/v1/traces
OTEL_EXPORTER_OTLP_TRACES_PROTOCOL=http/protobuf      # or http/json; gRPC is not accepted
OTEL_EXPORTER_OTLP_TRACES_HEADERS=X-Api-Key=<ingest key>
OTEL_SERVICE_NAME=checkout
OTEL_RESOURCE_ATTRIBUTES=deployment.environment.name=production,service.version=1.4.2
```

`deployment.environment.name` (or `deployment.environment`), `service.version` and `host.name` become the
spans' environment, release and host. Spans are kept as long as the app keeps its requests, and show as a
waterfall on the trace page, next to the requests and exceptions of the same trace id. A span keeps
at most 64 attributes (values cut at 4 KB) and 32 events; one request is at most 10 MB, as for the SDK.

## Building from source

Only for modifying Metriquee itself. The overlay adds the `build:` blocks back and retags the results
to `metriquee-local/*:dev`, so a local build can never overwrite a pulled release in the image store:

```bash
cd infrastructure
docker compose -f docker-compose.yml -f docker-compose.build.yml up -d --build
```

Needs the full checkout — the `dashboard` service builds from the sibling `../front`. To rebuild one
service, name it: `... up -d --build dashboard`.

## Backup and restore

`backup.sh` (Linux/macOS) and `backup.ps1` (Windows) sit next to `docker-compose.yml`; the installers
download them. Run from that directory, they write `BACKUP_DIR/metriquee-<UTC date-time>.tar.gz`
without stopping anything:

| In the archive | What it is |
|---|---|
| `mongo.archive.gz` | `mongodump` of the `logging` database (apps, keys, operators, settings, alerts, all telemetry) |
| `es-repo.tar` | The Elasticsearch snapshot repository with a new snapshot of the `log-events` data stream. Snapshots are incremental: the repository lives in its own `elasticsearch_backup` volume (`path.repo`) and each snapshot adds only what changed since the last one |
| `env` | A copy of `.env`. It holds `SECRETS_ENCRYPTION_KEY`, without which stored alert channel secrets cannot be read |
| `manifest` | Metriquee version, time, snapshot name |

`BACKUP_KEEP` (default 7) archives and Elasticsearch snapshots are kept; older ones are deleted by the
next run. **The archive contains secrets**: it is written readable by its owner only; copy it to
another machine or storage only you can read. A backup kept only on the same disk does not survive
that disk.

Nightly at 02:30 (Linux, `crontab -e`):

```cron
30 2 * * * cd /opt/metriquee && ./backup.sh >> backups/backup.log 2>&1
```

Windows (Task Scheduler, from an administrator prompt):

```powershell
schtasks /Create /TN "Metriquee backup" /SC DAILY /ST 02:30 /TR "powershell -NoProfile -ExecutionPolicy Bypass -File C:\metriquee\backup.ps1"
```

**Restore** replaces everything with the archive's contents:

```bash
./restore.sh backups/metriquee-20261213-023000.tar.gz     # Windows: .\restore.ps1 .\backups\metriquee-...tar.gz
```

It shows the backup's version and time and asks before changing anything, then stops the Metriquee
services (MongoDB and Elasticsearch keep running), replaces the `logging` database, replaces the
snapshot repository and restores `log-events` from the snapshot, and starts the stack, waiting until
every service is healthy. If the archived `.env` differs, it asks whether to take it over: the
storage passwords (MongoDB, RabbitMQ, Elasticsearch) stay as they are on this machine, because they
live in this machine's volumes; everything else, `SECRETS_ENCRYPTION_KEY` above all, comes from the
backup, and the previous file is kept as `.env.before-restore`. `--yes` / `-Yes` answers yes to both
questions. Restore onto the same `METRIQUEE_VERSION` the backup was taken with.

To move Metriquee to a new machine: install the same version there, copy an archive over and run
restore.

## Memory: resource profiles

Every container runs with a memory limit. The installer picks a profile from the memory Docker can
use and writes its values to `.env`:

| | small (≈4 GB) | medium (≈8 GB) | large (16 GB+) |
|---|---|---|---|
| Elasticsearch heap / limit | 512m / 1280m | 1g / 2g | 3g / 5g |
| MongoDB cache / limit | 0.25 GB / 768m | 1 GB / 2g | 2.5 GB / 4g |
| RabbitMQ watermark / limit | 200MiB / 384m | 300MiB / 512m | 600MiB / 1g |
| Ingest / worker / Query API | 256m / 384m / 384m | 384m / 768m / 768m | 512m / 1g / 1g |
| Dashboard (nginx) | 64m | 64m | 128m |

`METRIQUEE_PROFILE=small|medium|large` before running the installer overrides its guess. Each value
is a line in `.env` (`ES_HEAP`, `ES_MEM_LIMIT`, `MONGO_CACHE_GB`, `MONGO_MEM_LIMIT`,
`RABBITMQ_MEM_LIMIT`, `RABBITMQ_WATERMARK`, `INGEST_MEM_LIMIT`, `WORKER_MEM_LIMIT`, `QUERY_MEM_LIMIT`,
`DASHBOARD_MEM_LIMIT`); change it and run `docker compose up -d`. Keep the Elasticsearch heap at most
half its limit and the MongoDB cache about half its limit or less. The .NET services size their GC heap
from their container limit. When RabbitMQ reaches its watermark it stops taking messages and the
ingest API answers `503`, which the SDK retries: the queue backs up instead of the host swapping.

`tests/load/run.mjs` checks a profile under load (see [tests/README.md](../tests/README.md)). The small
profile took 1,000 http events/s (20 batches/s of 50, plus an exception and five log lines each) for
two minutes with no failed batch, a batch p95 of 6 ms, every event stored as it arrived, and no
container near its limit except Elasticsearch (about 80% of 1280m). That was measured on a workstation;
a slower disk or CPU lowers it, so run the test on the target host before relying on a number.

## Throughput: worker concurrency and scaling

The worker stores telemetry batches from the `batch-logs` queue. One worker processes
`WORKER_CONCURRENCY` batches in parallel (`.env`; `0`, the default, means one per CPU core it sees),
and within a batch it writes each kind of telemetry to MongoDB and its search documents to
Elasticsearch side by side. Batches are idempotent, so several workers can share the queue:

```bash
docker compose up -d --scale worker-service=3
```

The ingest API publishes over a pool of up to 8 RabbitMQ channels. Watch the queue depth in the
RabbitMQ management UI (or on the System page); a queue that keeps growing needs more workers or
more MongoDB/Elasticsearch capacity, not more ingest instances.

## Restart behaviour

Every long-running service carries `restart: unless-stopped`, so the stack comes back after a crash or
a host reboot without anyone logging in. It's `unless-stopped` rather than `always` deliberately: a
container you stopped on purpose stays stopped across a Docker daemon restart.

The one-shot `elasticsearch-init` / `kibana-init` containers intentionally have no
restart policy — other services depend on them with `service_completed_successfully`, which a
perpetually restarting container would never satisfy. On a reboot they simply don't re-run; the ES
users they create already live in the data volumes.

## Platform logs

`ingest-api`, `worker-service` and `query-api` write their own logs to the console (`docker compose logs`).
`LOG_FORMAT` in `.env` picks the format:

| `LOG_FORMAT` | Output |
|---|---|
| `text` (default) | Readable lines (.NET simple console). |
| `json` | One JSON object per line (.NET JSON console formatter, UTC timestamps, scopes included), for a log shipper such as Loki, Fluent Bit or Vector reading the container logs. |

Any other value stops the services at start with a message naming the setting. Apply a change with
`docker compose up -d`.

### Audit log

Superadmins see **Audit log** (`/system/audit`): sign-ins (failed ones too, with the reason and IP), account and
role changes, apps, API keys, retention changes and alert-channel secret reveals, kept **one year** in Mongo
(`audit_log`). Filter by period (up to a year), action group and the person's email.

### System logs in the dashboard

The same entries also go to Mongo (`system_logs`, kept **7 days** by a TTL index), and superadmins read
them on **System logs** (`/system/logs`): filter by service, minimum level, time range and text (message,
category or exception), turn on *Live* to refresh every 5 s, and open an entry for its full exception
with stack trace and inner exceptions. Each entry names its container, so the replicas of a scaled
worker can be told apart. No Docker socket is involved: each service writes its own entries.

Levels follow the usual .NET logging settings: `Information` and up by default (per-batch messages are
`Debug`, so a busy stack does not fill the collection). To store a different level than the console
shows, set it for this sink only in the service's `environment:`, e.g.
`Logging__SystemLogs__LogLevel__Default: Warning`. Writing is batched and never blocks a request; if
Mongo is down, up to 10,000 entries wait in memory and the oldest are dropped first (the console still
has them).

## System status

Superadmins see the whole stack on **System status** (`/system`), refreshed every 15 s, and a red bar
on every dashboard page while something is down:

- **Services**: ingest-api, query-api, every worker replica and the dashboard: operational, degraded
  (`/health/ready` fails a check) or down (no answer), with version, uptime, process CPU and memory,
  response time and, for workers, when each last stored a batch. *Logs* opens System logs for that service.
- **MongoDB** (ping, version, data size, connections), **Elasticsearch** (cluster colour, data disk,
  index count and size) and **RabbitMQ** (messages and consumers per queue, dead letters with the
  *Send back for processing* buttons).
- **Background tasks**: when each scheduled task and job type last ran, and whether it succeeded.
- **Host server**: CPU, memory, root disk, load and uptime, with 24-hour charts. Disk at 80% turns
  yellow, at 90% red.

The Query API runs all checks in parallel (2 s limit each) and keeps the result 10 s, so the page adds
no load however many people have it open.

**Host metrics** come from the host's `/proc` and root file system, mounted read-only into the worker
(`docker-compose.yml`, `worker-service.volumes`: `/proc:/host/proc:ro` and `/:/host/root:ro`). No Docker
socket is mounted. The worker records a reading every 30 s in Mongo `host_samples` (kept 24 hours).
Remove the two mounts to turn this off; the page then says it has no host data. On Docker Desktop
(Windows, macOS) the "host" is Docker's Linux VM, not your computer.

**Alerts about Metriquee itself**: on **Alerts**, add a rule with the condition *Metriquee down or host
disk full* and pick its Telegram or webhook channels. It fires when a service, MongoDB, Elasticsearch or
RabbitMQ has been down for more than 2 minutes, or the host disk passes 90%, and sends a recovery message
when it is back. The worker checks every 30 s through the Query API's status on the internal port 9090;
if the Query API itself stops answering, that is the alert. With every worker down no alert can be sent,
so watch the containers from outside too (an uptime check on the dashboard URL).

Defaults match `docker-compose.yml`; change them only if you renamed services:

| Setting (service) | Default | What |
|---|---|---|
| `SystemStatus__IngestHost` (query-api) | `ingest-api` | Ingest API host |
| `SystemStatus__WorkerHost` (query-api) | `worker-service` | Resolves to every worker replica |
| `SystemStatus__DashboardUrl` (query-api) | `http://metriquee-dashboard:8080/` | Dashboard nginx |
| `PlatformMonitor__StatusUrl` (worker) | `http://query-api:9090/status/system` | Where the worker reads System status |
| `PlatformMonitor__GraceSeconds` (worker) | `120` | How long a component is down before it alerts |
| `Host__ProcPath`, `Host__RootPath` (worker) | `/host/proc`, `/host/root` | Where the host mounts are |

## Metrics for Prometheus

`ingest-api`, `query-api` and each `worker-service` serve OpenTelemetry metrics in Prometheus format at
`/metrics` on port **9090**. The port is internal: no host port publishes it and nginx never proxies to
it (on the service port 8080 the path is 404). A Prometheus on the stack's network scrapes it:

```yaml
# docker-compose.override.yml, next to docker-compose.yml
services:
  prometheus:
    image: prom/prometheus
    networks: [metriquee-net]
    configs: [{ source: prometheus, target: /etc/prometheus/prometheus.yml }]
configs:
  prometheus:
    content: |
      scrape_configs:
        - job_name: metriquee
          dns_sd_configs:   # every worker replica too
            - names: [ingest-api, query-api, worker-service]
              type: A
              port: 9090
```

| Metric | Service | What |
|---|---|---|
| `http_server_request_duration_seconds` | all | request count and latency by route and status (ASP.NET Core) |
| `aspnetcore_rate_limiting_requests_total` | ingest | requests let through or refused (429) by the per-key limit |
| `metriquee_ingest_batches_total{outcome}` | ingest | `accepted`, or `broker_unavailable` (503) |
| `metriquee_ingest_events_total{kind}` | ingest | events in accepted batches |
| `metriquee_worker_batches_total{outcome}` | worker | `stored`, `failed` (requeued), `dead_lettered`, `skipped` (app deleted) |
| `metriquee_worker_events_total{kind}` | worker | events stored |
| `metriquee_worker_batch_duration_seconds` | worker | time to store a batch |
| `metriquee_worker_batch_lag_seconds` | worker | from ingest accepting a batch to it being stored |
| `metriquee_worker_mongo_write_duration_seconds{collection}` | worker | each Mongo insert |
| `metriquee_worker_search_write_duration_seconds` | worker | each Elasticsearch bulk request |
| `metriquee_worker_queue_messages{queue}` | worker | messages waiting in each work and dead-letter queue |
| `metriquee_worker_sdk_dropped_events_total` | worker | events app SDKs dropped while the platform was unreachable |
| `metriquee_worker_search_rejected_total` | worker | search documents Elasticsearch refused for good |

The .NET runtime (`dotnet_*`: GC, memory, thread pool) and Kestrel connection metrics come with them.

## Continuous integration

[`.github/workflows/ci.yml`](../.github/workflows/ci.yml) runs on every pull request and push to `main`,
its jobs in parallel (about 10–15 minutes):

| Job | What |
|---|---|
| build and test | `dotnet test Metriquee.sln`, Testcontainers integration tests included |
| dashboard | `npm run lint`, `format:check`, `typecheck`, `test` (Vitest) |
| build (×4) | every service image (amd64, not pushed) |
| compose | every overlay combination resolves; installers and backup scripts parse |
| e2e | `tests/e2e/run.mjs`: the stack from this commit with the SDK and sample from their `main` |

Release builds only run on tags, so without this a broken Dockerfile or compose typo would not surface
until someone cut a release. [`load.yml`](../.github/workflows/load.yml) runs the k6 load test nightly.

## Data at rest

Metriquee stores what apps send, request and response bodies included (after the SDK's masking), in
the MongoDB and Elasticsearch volumes and in backup archives. It does not encrypt them itself: put the
Docker data directory (`/var/lib/docker`, or wherever your volumes live) and the backup directory on an
encrypted disk, LUKS on Linux, BitLocker on Windows, FileVault on macOS.

Bodies are also written to the search index so Search can find text in them. Where bodies can hold
personal data that nobody needs to search, turn that off per app under **App settings → Search**:
bodies are then still kept and shown in a request's details, but not indexed.

## Configuration & secrets

- All credentials and host ports are set in `infrastructure/.env` (see `.env.example`). **There are
  no default passwords:** the installers generate them, `dev-env.sh` / `dev-env.ps1` do the same for
  local development, and the compose files refuse to start while any `*_PASSWORD` is empty.
- App settings are environment-overridable (`Section__Key` / `Section__Key__0`); committed
  `appsettings.json` files carry no credentials — compose passes them in from `.env`.
- Alerting secrets (Telegram `botToken`, webhook `secret`, webhook headers) are encrypted in Mongo with
  `SECRETS_ENCRYPTION_KEY` (AES-256-GCM) and shown masked in the API; admins can reveal them. Signed webhooks use
  `X-Metriquee-Signature: sha256=<hmac>`.

See [`../infrastructure/README.md`](../infrastructure/README.md) for the full port/credential tables.
