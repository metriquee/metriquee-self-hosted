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

The installer checks for Docker, resolves the newest release, downloads the compose files for that
tag, asks a few questions (production vs development, credentials, ports), writes a `.env`, pulls the
images, and starts the stack.

**Linux / macOS**
```bash
curl -fsSL https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/install.sh | bash
```

**Windows (PowerShell)**
```powershell
irm https://raw.githubusercontent.com/metriquee/metriquee-self-hosted/main/infrastructure/install.ps1 | iex
```

Environment overrides, both scripts:

| Variable | Effect |
|---|---|
| `METRIQUEE_VERSION` | Install a specific release instead of the newest (e.g. `1.2.3`). |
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

For the dev overlay also fetch `docker-compose.dev.yml` and `nginx/default.conf` (the `nginx` service
bind-mounts it).

Each GitHub release also attaches `metriquee-<version>.tar.gz` containing the compose files,
`.env.example`, and both installers, pinned to that version — useful for air-gapped installs
alongside `docker save` of the four images.

## Upgrading and rolling back

```bash
# edit METRIQUEE_VERSION in .env, then:
docker compose pull && docker compose up -d
```

Rollback is the same operation with an older version. Data lives in the named volumes
(`mongo_data`, `elasticsearch_data`, `minio_data`, `rabbitmq_data`) and is untouched by either.

> Downgrading across a release that changed a Mongo/Elasticsearch schema is not automatically safe —
> check the release notes before rolling back over a migration.

## Production vs development

The stack is split into compose files so production users only run the core platform:

| File | Contents |
|---|---|
| `docker-compose.yml` | **Production** — Elasticsearch, RabbitMQ, MongoDB, MinIO, ingest/worker/query APIs, dashboard. |
| `docker-compose.dev.yml` | **Dev/admin overlay** — nginx reverse proxy, Kibana, mongo-express, Nginx Proxy Manager. |
| `docker-compose.build.yml` | **Build overlay** — replaces the four published images with local builds. |

```bash
# Production
docker compose up -d

# Development (core + admin tools)
docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d
```

In production there is no bundled proxy: apps ingest directly to the ingest API (`INGEST_API_PORT`,
default `5000`), or you put your own ingress/TLS in front and set `INGEST_BASE_URL` accordingly. The
dev overlay adds an nginx convenience proxy on `INGEST_PORT` (default `8080`).

## Building from source

Only for modifying Metriquee itself. The overlay adds the `build:` blocks back and retags the results
to `metriquee-local/*:dev`, so a local build can never overwrite a pulled release in the image store:

```bash
cd infrastructure
docker compose -f docker-compose.yml -f docker-compose.build.yml up -d --build
```

Needs the full checkout — the `dashboard` service builds from the sibling `../front`. To rebuild one
service, name it: `... up -d --build dashboard`.

## Restart behaviour

Every long-running service carries `restart: unless-stopped`, so the stack comes back after a crash or
a host reboot without anyone logging in. It's `unless-stopped` rather than `always` deliberately: a
container you stopped on purpose stays stopped across a Docker daemon restart.

The one-shot `elasticsearch-init` / `minio-init` / `kibana-init` containers intentionally have no
restart policy — other services depend on them with `service_completed_successfully`, which a
perpetually restarting container would never satisfy. On a reboot they simply don't re-run; the ES
user and MinIO bucket they create already live in the data volumes.

## Continuous integration

[`.github/workflows/ci.yml`](../.github/workflows/ci.yml) builds all four images on every pull request
and push to `main` (amd64, no push), validates all three compose overlay combinations, and parses both
installers. Release builds only run on tags, so without this a broken Dockerfile or compose typo would
not surface until someone cut a release.

## Configuration & secrets

- All credentials and host ports are set in `infrastructure/.env` (see `.env.example`). **There are
  no default passwords:** the installers generate them, `dev-env.sh` / `dev-env.ps1` do the same for
  local development, and the compose files refuse to start while any `*_PASSWORD` is empty.
- App settings are environment-overridable (`Section__Key` / `Section__Key__0`); committed
  `appsettings.json` files carry no credentials — compose passes them in from `.env`.
- Alerting secrets (Telegram `botToken`, webhook `secret`) live in Mongo and are write-only over the
  API; encryption-at-rest is a deployment concern. Signed webhooks use
  `X-Metriquee-Signature: sha256=<hmac>`.

See [`../infrastructure/README.md`](../infrastructure/README.md) for the full port/credential tables.
