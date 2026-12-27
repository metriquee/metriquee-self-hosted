# 05 — Production guide

Everything needed to run Metriquee for real: what server to rent, how to install it, put HTTPS in front,
close the firewall, back it up, upgrade, grow, watch, and secure it, and what to do when something
goes wrong. For running it on your laptop while changing the code, see
[04 — Local development](04-local-development.md).

1. [Requirements](#requirements)
2. [Resource profiles](#resource-profiles)
3. [Install](#install)
4. [HTTPS and a reverse proxy](#https-and-a-reverse-proxy)
5. [Firewall](#firewall)
6. [Backup and restore](#backup-and-restore)
7. [Upgrade](#upgrade)
8. [Scaling](#scaling)
9. [Monitoring](#monitoring)
10. [Security checklist](#security-checklist)
11. [Troubleshooting](#troubleshooting)
12. [More: single sign-on, OTLP, building from source, CI](#more)

## Requirements

Metriquee is a set of Docker containers: Elasticsearch, MongoDB, RabbitMQ, three .NET services and
the dashboard. The host needs **Docker Engine with the Compose plugin** (`docker compose`, v2) and
nothing else: no .NET, no Node, no source checkout.

| | Minimum (try it out) | Recommended production server |
|---|---|---|
| CPU | 2 vCPU | **8 vCPU** |
| Memory | 4 GB (small profile) | **64 GB** |
| Disk | 40 GB SSD | **4 TB NVMe**, on a volume you can grow |
| Operating system | any 64-bit Linux with Docker; Windows or macOS with Docker Desktop for tests only | **Ubuntu 24.04 LTS** |
| Network | — | **1 Gbit/s** |
| CPU architecture | `amd64` or `arm64` | either |

The recommended server is sized for about **20 instrumented services with logs never deleted**
(retention set to *Unlimited*). Elasticsearch and MongoDB both grow with every stored event, and
Elasticsearch uses free memory as file system cache for fast searches, so memory and disk are what run
out first, not CPU. With fewer services or a retention limit (Settings → Storage, or per app) a smaller
server is enough; the [resource profiles](#resource-profiles) and the load test below tell you how small.

**Disk: plan to grow.** Put the Docker data directory (`/var/lib/docker`, which holds the volumes) on
a disk or cloud volume that can be enlarged without reinstalling, and **add disk when usage reaches
75%**. The System status page shows the host disk and turns yellow at 80% and red at 90%; at 95%
Elasticsearch stops accepting writes (see [Troubleshooting](#troubleshooting)), so 75% leaves time to act.
Keep backups on a different disk or machine (see [Backup and restore](#backup-and-restore)).

Production uses Linux. Docker Desktop on Windows and macOS runs the stack in a small VM with its own
memory limit; fine for evaluation, not for production.

## Resource profiles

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

`tests/load/run.mjs` checks a profile under load (see [tests/README.md](../tests/README.md)). Each
batch carries 50 http events plus an exception, a runtime metrics sample and five log lines; every run
below lasted two minutes and ended with no failed batch, no dropped iteration, every accepted event
stored within a few seconds and no container killed or restarted:

| Profile | http events/s | Batch p50 / p95 / p99 | Highest memory use at the end |
| --- | --- | --- | --- |
| small | 1,000 | 5.0 / 8.9 / 11.6 ms | Elasticsearch about 85% of 1280m |
| small | 4,000 | 5.2 / 10.4 / 15.4 ms | Elasticsearch about 85% of 1280m, MongoDB 583m of 768m |
| medium | 4,000 | 5.2 / 13.5 / 30.9 ms | Elasticsearch 1.64g of 2g |
| medium | 8,000 | 8.6 / 19.5 / 31.6 ms | Elasticsearch 1.66g of 2g, MongoDB 1.16g of 2g |

Elasticsearch sits near its limit because its heap is half of it and the rest is file system cache, as
intended. Right after the medium run at 4,000 events/s (480,000 requests in the last few minutes), the
dashboard's reads over 24 hours or 7 days answered in under 150 ms (p95) because they come from the
minute and hour rollups, while the overview, endpoints and request chart over the last hour took about
1 s: up to an hour they are counted from the requests themselves, so their time grows with the number
of requests in that hour. These were measured on a workstation (December 2026); a slower disk or CPU lowers them, so
run the test on the target host before relying on a number.

### The recommended 64 GB server

The installer's largest profile is sized for 16 GB. On the recommended 64 GB server, start from
`METRIQUEE_PROFILE=large` and then raise the limits in `.env`, leaving about a quarter of the memory
to the operating system and the file system cache:

```bash
ES_HEAP=12g              # Elasticsearch heap: at most half its limit, never above 31g
ES_MEM_LIMIT=24g
MONGO_CACHE_GB=8         # MongoDB cache: about half its limit
MONGO_MEM_LIMIT=16g
RABBITMQ_MEM_LIMIT=2g
RABBITMQ_WATERMARK=1GiB
INGEST_MEM_LIMIT=1g
WORKER_MEM_LIMIT=2g      # per worker replica; two replicas, see Scaling
QUERY_MEM_LIMIT=2g
DASHBOARD_MEM_LIMIT=128m
```

That is about 49 GB of limits with two workers. Run `docker compose up -d` to apply it, then check it
with the load test at the rate your services will really send, and watch the containers' memory on
System status for the first weeks.

## Install

### Guided installer (recommended)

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

### Manual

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

### Production vs development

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

### After the first start

1. Open the dashboard at `http://<server>:8380` (or your HTTPS address, once the proxy is in place)
   and create the first account: it becomes the **superadmin**, and registration then closes. Do it
   right after the install, before anyone else can reach the page.
2. Under **Settings → Storage**, set the default retention for new apps (or *Unlimited*).
3. **Register app** for each service, and give each one its connection string
   (`https://<key>@<host>/ingest`). The key is shown once.
4. Set up [backups](#backup-and-restore), an alert channel and the *Metriquee down or host disk full*
   rule ([Monitoring](#monitoring)).

### Images, versions and provenance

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

#### Versioning

Tags per release: `1.2.3` · `1.2` · `1` · `latest` · `sha-<commit>`. Pre-releases (`1.2.3-rc.1`) get
only the exact version and the sha tag — they never move `latest` or the floating tags.

`METRIQUEE_VERSION` in `.env` selects the tag; `METRIQUEE_IMAGE_NAMESPACE` selects the registry
namespace (point it at an internal mirror or your own fork's packages).

#### Knowing what you're running

The Query API reports its own build at `GET /api/version` (operator-authenticated), and the dashboard
shows it in the sidebar footer and on **Settings → Build**. Quote that in bug reports.

The version is baked into the image at build time (`ARG APP_VERSION` / `GIT_SHA`), not read from
`.env` — so it stays truthful even if someone edits `METRIQUEE_VERSION` without pulling. A build from
source reports `0.0.0-dev` ("Unreleased build" in the UI) rather than claiming a release number. Every
image also carries the same values as env vars for `docker exec <service> env | grep METRIQUEE` and as
OCI labels for `docker inspect`.

#### Verifying provenance

Each published manifest carries a signed, GitHub-issued build provenance attestation:

```bash
gh attestation verify oci://ghcr.io/metriquee/query-api:1.2.3 --owner metriquee
```

## HTTPS and a reverse proxy

A Metriquee install publishes **one port, `METRIQUEE_PORT` (default `8380`)**. The dashboard
container's nginx routes it:

| Path | Goes to |
|---|---|
| `/` | the dashboard (static SPA) |
| `/api/` | the Query API |
| `/ingest/` | the ingest API, with the `/ingest` prefix stripped |
| `/mcp`, `/oauth/`, `/.well-known/oauth-*` | the Query API: the MCP server and its sign-in ([AI assistants](#ai-assistants-mcp)) |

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

## Firewall

Metriquee publishes **one port, `METRIQUEE_PORT`** (default `8380`). MongoDB, Elasticsearch, RabbitMQ
and the services' own ports are reachable only on the internal Docker network; only the
development overlay (`docker-compose.dev.yml`) publishes them, so never run it on a production server.

Open only what clients need:

| Where the reverse proxy runs | Open to the internet | `METRIQUEE_PORT` |
|---|---|---|
| On the same server (recommended) | `443` (and `80` for certificate renewal and the redirect), SSH for you | bound to loopback: `METRIQUEE_PORT=127.0.0.1:8380` |
| On another machine | SSH for you | open to the proxy's address only |
| No proxy (trusted LAN only) | nothing | open to the LAN only |

**Docker bypasses `ufw`.** A port Docker publishes is opened in Docker's own iptables chains, before
`ufw`'s rules run, so `ufw deny 8380` does **not** close it. Close it one of these ways:

- bind it to loopback in `.env` (`METRIQUEE_PORT=127.0.0.1:8380`), the simplest and the default advice
  when the proxy is on the same server;
- use the cloud provider's firewall (security group), which sits outside the server;
- or add rules to Docker's `DOCKER-USER` chain.

On Ubuntu 24.04 with the proxy on the same server:

```bash
sudo ufw default deny incoming
sudo ufw default allow outgoing
sudo ufw allow OpenSSH
sudo ufw allow 80/tcp
sudo ufw allow 443/tcp
sudo ufw enable
# and in Metriquee's .env: METRIQUEE_PORT=127.0.0.1:8380, then docker compose up -d
```

Apps send telemetry to the same address as the dashboard (`/ingest`), so there is no second port to
open for them. Outgoing traffic the server needs: the container registry (`ghcr.io`) and GitHub for
installs and upgrades, and your alert channels (Telegram, webhooks).

Check from another machine that only the expected ports answer, e.g. `nmap -Pn <server>`.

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

**Test a restore** on another machine (or a throwaway VM) after setting backups up and then every few
months: a backup that was never restored is a hope, not a backup.

## Upgrade

Read the release notes first: they say when a release cannot be upgraded to in place.

> The rewrite released after `0.1.x` stores data differently: **upgrading from `0.1.x` is not
> supported**. Back up anything you need, remove the old stack with `docker compose down -v`, and
> install the new release clean.

Every other upgrade:

1. Take a backup: `./backup.sh` (Windows: `.\backup.ps1`).
2. Set the new version and pull it:

   ```bash
   # edit METRIQUEE_VERSION in .env (e.g. 1.3.0), then:
   docker compose pull && docker compose up -d
   ```

   Or re-run the installer of that release, which keeps your `.env` if you say so and pins the
   release's own image tags:
   `curl -fsSL https://github.com/metriquee/metriquee-self-hosted/releases/download/v1.3.0/install.sh | bash`.
   Since compose files can change between releases, the installer route also brings the new
   `docker-compose.yml`; with the manual route, download the release's `docker-compose.yml` too.
3. Check **System status**: every service operational and showing the new version.

**Rollback** is the same operation with the older version. Data lives in the named volumes
(`mongo_data`, `elasticsearch_data`, `rabbitmq_data`) and is untouched by either.

> Downgrading across a release that changed a MongoDB or Elasticsearch schema is not automatically
> safe: check the release notes, and restore the backup from step 1 if in doubt.

## Scaling

Metriquee runs on one server. It grows up first (more memory and disk for Elasticsearch and MongoDB,
by raising the limits in `.env`), and its worker grows out on that same server.

### Worker concurrency and replicas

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

### What to grow when

| Sign | Grow |
|---|---|
| `batch-logs` queue keeps growing, worker batch lag rising | worker replicas or `WORKER_CONCURRENCY`; if workers are idle waiting, MongoDB/Elasticsearch |
| Slow searches and long time ranges, Elasticsearch near its memory limit | `ES_HEAP` / `ES_MEM_LIMIT`, and server memory for the file system cache |
| MongoDB near its memory limit, slow overview pages | `MONGO_CACHE_GB` / `MONGO_MEM_LIMIT` |
| Ingest answers `503` | RabbitMQ watermark reached because workers fall behind: workers first, then `RABBITMQ_*` |
| Ingest answers `429` | an app sends more than `INGEST_RATE_LIMIT_PER_SECOND` (default 100 requests/s per key) |
| Host disk above 75% | the disk (or set retention limits) |

## Monitoring

### System status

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

### Metrics for Prometheus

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

### Platform logs

`ingest-api`, `worker-service` and `query-api` write their own logs to the console (`docker compose logs`).
`LOG_FORMAT` in `.env` picks the format:

| `LOG_FORMAT` | Output |
|---|---|
| `text` (default) | Readable lines (.NET simple console). |
| `json` | One JSON object per line (.NET JSON console formatter, UTC timestamps, scopes included), for a log shipper such as Loki, Fluent Bit or Vector reading the container logs. |

Any other value stops the services at start with a message naming the setting. Apply a change with
`docker compose up -d`.

#### Audit log

Superadmins see **Audit log** (`/system/audit`): sign-ins (failed ones too, with the reason and IP), account and
role changes, apps, API keys, retention changes, alert-channel secret reveals and everything AI assistants do, kept **one year** in Mongo
(`audit_log`). Filter by period (up to a year), action group and the person's email.

#### System logs in the dashboard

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

### Restart behaviour

Every long-running service carries `restart: unless-stopped`, so the stack comes back after a crash or
a host reboot without anyone logging in. It's `unless-stopped` rather than `always` deliberately: a
container you stopped on purpose stays stopped across a Docker daemon restart.

The one-shot `elasticsearch-init` / `kibana-init` containers intentionally have no
restart policy — other services depend on them with `service_completed_successfully`, which a
perpetually restarting container would never satisfy. On a reboot they simply don't re-run; the ES
users they create already live in the data volumes.

## Security checklist

Before you give the address to anyone:

- [ ] **HTTPS** in front of the dashboard ([reverse proxy](#https-and-a-reverse-proxy)); plain HTTP
      only on a trusted LAN.
- [ ] **Only the proxy reaches `METRIQUEE_PORT`**; no storage ports published, no dev overlay
      ([Firewall](#firewall)).
- [ ] **First account created by you** right after the install (it becomes the superadmin and closes
      registration). Invite everyone else with the least role they need.
- [ ] **Disk encryption** for the Docker data directory and the backup directory (see
      [Data at rest](#data-at-rest)). Telemetry holds request bodies, user ids and emails.
- [ ] **`.env` kept secret.** It holds every storage password and `SECRETS_ENCRYPTION_KEY`. Keep it
      readable by root (or the Docker admin user) only: `chmod 600 .env`. Never commit it.
- [ ] **A copy of `SECRETS_ENCRYPTION_KEY` and `.env` outside the server**, in a password manager or
      secret store. Without the key, stored alert channel secrets and the single sign-on client secret
      cannot be read after a rebuild. Backup archives contain `.env` too: store them where only you
      can read them, and never next to the data only.
- [ ] **Backups** scheduled, copied off the server, and a restore tested.
- [ ] **Updates**: the host OS (`unattended-upgrades` on Ubuntu) and Metriquee (watch the
      [releases](https://github.com/metriquee/metriquee-self-hosted/releases); security fixes go into
      the latest release only, see [SECURITY.md](../SECURITY.md)).
- [ ] **SSH** with keys only, no password login, no root login.
- [ ] **Retention** set on purpose for data that holds personal data, and body indexing turned off
      for apps whose bodies nobody needs to search ([Data at rest](#data-at-rest)).
- [ ] **Alerts** about Metriquee itself, and an uptime check on the dashboard URL from outside.
- [ ] The **audit log** (`/system/audit`) reviewed now and then.
- [ ] **AI assistants (MCP)** left off unless someone uses them; if on, only the apps and tools you need.

### Data at rest

Metriquee stores what apps send, request and response bodies included (after the SDK's masking), in
the MongoDB and Elasticsearch volumes and in backup archives. It does not encrypt them itself: put the
Docker data directory (`/var/lib/docker`, or wherever your volumes live) and the backup directory on an
encrypted disk, LUKS on Linux, BitLocker on Windows, FileVault on macOS.

Bodies are also written to the search index so Search can find text in them. Where bodies can hold
personal data that nobody needs to search, turn that off per app under **App settings → Search**:
bodies are then still kept and shown in a request's details, but not indexed.

### Configuration and secrets

- All credentials and host ports are set in `infrastructure/.env` (see `.env.example`). **There are
  no default passwords:** the installers generate them, `dev-env.sh` / `dev-env.ps1` do the same for
  local development, and the compose files refuse to start while any `*_PASSWORD` is empty.
- App settings are environment-overridable (`Section__Key` / `Section__Key__0`); committed
  `appsettings.json` files carry no credentials — compose passes them in from `.env`.
- Alerting secrets (Telegram `botToken`, webhook `secret`, webhook headers) are encrypted in Mongo with
  `SECRETS_ENCRYPTION_KEY` (AES-256-GCM) and shown masked in the API; admins can reveal them. Signed webhooks use
  `X-Metriquee-Signature: sha256=<hmac>`.

See [`../infrastructure/README.md`](../infrastructure/README.md) for the full port/credential tables.

## Troubleshooting

Start with `docker compose ps` (state and health of every container) and
`docker compose logs --tail 200 <service>`. If the dashboard opens, **System status** and
**System logs** usually name the problem.

**`docker compose up` refuses to start: `required variable … is missing a value`.** A `*_PASSWORD` or
`SECRETS_ENCRYPTION_KEY` is empty in `.env`. There are no defaults; the installer or `dev-env.sh`
generates them.

**A container keeps restarting.** `docker inspect --format '{{.State.OOMKilled}}' <container>` prints
`true` when it ran out of memory: raise its `*_MEM_LIMIT` (and the heap or cache with it) in `.env`,
then `docker compose up -d`. Otherwise its logs say why.

**MongoDB exits right after start on a new Linux kernel.** Kernels 6.19 to 7.0.13 crash `mongod`
unless `GLIBC_TUNABLES=glibc.pthread.rseq=1` is set; the compose file sets it. Keep it if you change
the MongoDB service.

**Nothing is stored any more, worker logs show Elasticsearch `index read-only` / `flood stage`.** The
disk passed 95%. Free or add disk; Elasticsearch lifts the block by itself once usage falls under 90%.

**Apps get `503` from `/ingest`.** RabbitMQ reached its memory watermark because the workers fall
behind, or RabbitMQ is down. The SDK keeps the data and retries. Check the queue on System status and
the worker logs; see [Scaling](#scaling).

**Apps get `429`.** One ingest key sends more than `INGEST_RATE_LIMIT_PER_SECOND` requests a second.
The SDK retries after `Retry-After`; raise the limit or send bigger batches.

**Apps get `401`.** The key in the connection string was deleted or mistyped. Register a key again for
that app and update its connection string.

**The connection string shown says `localhost` or `http://`.** It is built from the address the
dashboard was opened on. Open the dashboard on the address apps use (through the proxy), and if the
proxy is on another machine, list it in `TRUSTED_PROXIES`, otherwise its `X-Forwarded-*` headers are
ignored. `INGEST_BASE_URL` overrides it when apps must use another address.

**Sign-in does not stick behind the proxy.** The proxy must pass `Host` and `X-Forwarded-Proto`. Over
HTTPS the session cookie is `Secure`, so a proxy that talks HTTPS to the browser but says `http` (or
nothing) confuses it.

**`docker pull` fails with `denied` or `manifest unknown`.** `METRIQUEE_VERSION` names a release that
does not exist, or the server cannot reach `ghcr.io`. The images are public; no `docker login`.

**The dashboard loads but every page errors.** The Query API is not ready: `docker compose ps`, then
`docker compose exec dashboard wget -qO- http://query-api:8080/health/ready`.

**Events arrive late.** Ingestion is asynchronous; a few seconds is normal. Minutes mean the workers
fall behind: watch `metriquee_worker_batch_lag_seconds` or the queue on System status.

**Host data is empty on System status.** The worker's `/proc` and `/` mounts were removed, or you run
Docker Desktop, where the "host" is Docker's VM.

## More

### Single sign-on (OpenID Connect)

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

### AI assistants (MCP)

Every instance has an MCP server (Streamable HTTP) at `<your Metriquee address>/mcp`. It is **off by default**
and answers 404 until a superadmin turns it on under **Settings → AI assistants (MCP)**. `MCP_ENABLED=true` in
`.env` starts a new install with it on; once the card has been saved, the card decides.

What an assistant reads goes to the provider of its model. That includes log messages, exception text and
request details of the apps you open to it, so choose the apps in the card.

- **Connecting.** The **Connect AI** page (`/connect`) has the URL to copy and the steps for Claude, ChatGPT,
  Cursor and Claude Code. Claude and ChatGPT connect from their provider's servers, so they need an `https`
  address that is reachable from the internet; Cursor and Claude Code run on your computer and also work with a
  local address.
- **Signing in.** OAuth with the person's own Metriquee account (single sign-on included), where they choose
  **Read only** (preselected) or, as an admin, **Read and make changes**. Clients without OAuth can send a
  personal API token as `Authorization: Bearer <token>`. Session cookies are not accepted on `/mcp`.
- **What it can do.** Read tools cover apps, exceptions, logs, search, requests, traces, endpoints, metrics,
  health, uptime, SLOs and alert history. Three tools make changes: updating an issue, commenting on it and
  setting a log level. A read-only connection acts as a viewer. Users, keys, tokens, channel secrets, app
  deletion and retention cannot be reached.
- **The card** switches single tools off, limits the apps, the calls per minute for each person and the rows
  in an answer, and lists the connected clients with a **Disconnect** button.
- **Activity.** Connections, settings changes and every call are in the audit log, group `mcp`.

A connection ends after 60 days without use. The proxy in front must pass `/mcp`, `/oauth/` and
`/.well-known/` through and keep the original host and scheme, because the sign-in addresses are built from them.

### Traces from OpenTelemetry (OTLP)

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

### Building from source

Only for modifying Metriquee itself. The overlay adds the `build:` blocks back and retags the results
to `metriquee-local/*:dev`, so a local build can never overwrite a pulled release in the image store:

```bash
cd infrastructure
docker compose -f docker-compose.yml -f docker-compose.build.yml up -d --build
```

Needs the full checkout — the `dashboard` service builds from the sibling `../front`. To rebuild one
service, name it: `... up -d --build dashboard`.

### Continuous integration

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
