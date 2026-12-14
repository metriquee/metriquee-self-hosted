#!/usr/bin/env bash
# =============================================================================
# Metriquee installer (Linux / macOS)
#
# One-liner (newest release; replace latest/download with download/v1.2.3 for a given one):
#   curl -fsSL https://github.com/metriquee/metriquee-self-hosted/releases/latest/download/install.sh | bash
#
# Or download and run:
#   ./install.sh
#
# Metriquee runs from prebuilt multi-arch images on GHCR, so this script never
# compiles anything: it checks Docker, downloads the compose files for a pinned
# release, asks a few questions (production vs development, credentials, ports),
# writes a .env, pulls the images, and starts the stack. No git, no .NET SDK,
# no Node — a few hundred MB of images instead of a multi-GB toolchain.
#
# Environment overrides:
#   METRIQUEE_VERSION   release to install (e.g. 1.4.2). Default: the release this
#                       script is attached to; from the repository, the newest release.
#   METRIQUEE_DIR       install directory. Default: ./metriquee
#   METRIQUEE_BUILD=1   build the images from source instead of pulling them.
#                       Requires a full source checkout; run from infrastructure/.
# =============================================================================
set -euo pipefail

REPO_SLUG="metriquee/metriquee-self-hosted"
RAW_BASE="https://raw.githubusercontent.com/${REPO_SLUG}"
API_BASE="https://api.github.com/repos/${REPO_SLUG}"

# The release workflow writes the version into the copy attached to each GitHub
# Release, so that installer always installs the images of its own release.
RELEASE_VERSION=""

# --- pretty output ----------------------------------------------------------
if [ -t 1 ]; then
  BOLD=$'\033[1m'; RED=$'\033[31m'; GRN=$'\033[32m'; YLW=$'\033[33m'; CYN=$'\033[36m'; RST=$'\033[0m'
else
  BOLD=""; RED=""; GRN=""; YLW=""; CYN=""; RST=""
fi
info() { printf '%s\n' "${CYN}==>${RST} $*"; }
ok()   { printf '%s\n' "${GRN}OK ${RST} $*"; }
warn() { printf '%s\n' "${YLW}!! ${RST} $*"; }
die()  { printf '%s\n' "${RED}ERROR:${RST} $*" >&2; exit 1; }

# --- read from the real terminal even when piped from curl -------------------
if [ -e /dev/tty ] && { exec 3</dev/tty; } 2>/dev/null; then
  TTY_OK=1
else
  TTY_OK=0
  warn "No interactive terminal detected; using safe defaults (production + generated passwords)."
fi
ask() { # ask VAR "prompt" "default"
  local __var=$1 __prompt=$2 __default=$3 __in=""
  if [ "$TTY_OK" = 1 ]; then
    printf '%s' "${__prompt} [${__default}]: " > /dev/tty
    IFS= read -r __in <&3 || true
  fi
  printf -v "$__var" '%s' "${__in:-$__default}"
}
choose() { # choose VAR "prompt" "default-number" option1 option2 ...
  local __var=$1 __prompt=$2 __def=$3; shift 3
  local __opts=("$@") __i __in=""
  if [ "$TTY_OK" = 1 ]; then
    printf '%s\n' "$__prompt" > /dev/tty
    for __i in "${!__opts[@]}"; do printf '  %d) %s\n' "$((__i+1))" "${__opts[$__i]}" > /dev/tty; done
    printf '%s' "Choice [${__def}]: " > /dev/tty
    IFS= read -r __in <&3 || true
  fi
  __in=${__in:-$__def}
  printf -v "$__var" '%s' "$__in"
}
gen_pass() {
  if command -v openssl >/dev/null 2>&1; then openssl rand -hex 16
  else LC_ALL=C tr -dc 'A-Za-z0-9' < /dev/urandom | head -c 24; fi
}

printf '%s\n' "${BOLD}Metriquee — self-hosted telemetry platform installer${RST}"
echo

# --- 1. requirements --------------------------------------------------------
info "Checking requirements..."
if ! command -v docker >/dev/null 2>&1; then
  die "Docker is not installed. Install Docker Engine / Docker Desktop first: https://docs.docker.com/get-docker/"
fi
if docker compose version >/dev/null 2>&1; then
  DC="docker compose"
elif command -v docker-compose >/dev/null 2>&1; then
  DC="docker-compose"
else
  die "Docker Compose is not available. Install the Compose plugin: https://docs.docker.com/compose/install/"
fi
if ! docker info >/dev/null 2>&1; then
  die "The Docker daemon is not running (or you lack permission). Start Docker and re-run."
fi
command -v curl >/dev/null 2>&1 || die "curl is required to download the compose files."
ok "Docker and Compose are ready ($DC)."

# --- 2. pick the release ----------------------------------------------------
# A pinned version is the whole point: it makes the install reproducible, makes
# support answerable ("which version?"), and makes rollback a one-line edit.
resolve_latest() {
  curl -fsSL "${API_BASE}/releases/latest" 2>/dev/null \
    | sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"v\{0,1\}\([^"]*\)".*/\1/p' \
    | head -n1
}

VERSION="${METRIQUEE_VERSION:-$RELEASE_VERSION}"
if [ -z "$VERSION" ]; then
  info "Looking up the newest release..."
  VERSION="$(resolve_latest || true)"
  [ -n "$VERSION" ] || die "Could not reach the GitHub API to find the newest release. Set METRIQUEE_VERSION=x.y.z and re-run."
fi
VERSION="${VERSION#v}"
REF="v${VERSION}"
ok "Installing Metriquee ${VERSION}"

# --- 3. locate or download the compose files --------------------------------
if [ -f "docker-compose.yml" ] && grep -q "metriquee-platform" docker-compose.yml 2>/dev/null; then
  PROJECT_DIR="$(pwd)"
  ok "Found Metriquee compose files in $(pwd) — using them as-is."
else
  TARGET="${METRIQUEE_DIR:-metriquee}"
  info "Downloading compose files into ${TARGET}/ ..."
  mkdir -p "$TARGET"
  for f in docker-compose.yml docker-compose.dev.yml docker-compose.build.yml .env.example backup.sh restore.sh; do
    curl -fsSL "${RAW_BASE}/${REF}/infrastructure/${f}" -o "${TARGET}/${f}" \
      || die "Failed to download ${f} from ${REF}. Check the version and your network."
  done
  chmod +x "${TARGET}/backup.sh" "${TARGET}/restore.sh"
  PROJECT_DIR="$TARGET"
  ok "Downloaded into ${TARGET}/."
fi
cd "$PROJECT_DIR"

# --- 4. mode ----------------------------------------------------------------
echo
choose MODE_CHOICE "Which stack do you want to run?" 1 \
  "Production  (core services only)" \
  "Development (core services + Kibana, mongo-express, Nginx Proxy Manager)"
if [ "$MODE_CHOICE" = "2" ]; then
  COMPOSE_FILES=(-f docker-compose.yml -f docker-compose.dev.yml)
  MODE="development"
else
  COMPOSE_FILES=(-f docker-compose.yml)
  MODE="production"
fi

# Opt-in source build. Only possible from a full checkout, because the dashboard
# image builds from a sibling ../front directory.
BUILD_FROM_SOURCE=0
if [ "${METRIQUEE_BUILD:-0}" = "1" ]; then
  if [ -f "docker-compose.build.yml" ] && [ -f "Metriquee.IngestApi/Dockerfile" ] && [ -f "../front/Dockerfile" ]; then
    COMPOSE_FILES+=(-f docker-compose.build.yml)
    BUILD_FROM_SOURCE=1
    warn "METRIQUEE_BUILD=1 — building images from source instead of pulling."
  else
    die "METRIQUEE_BUILD=1 needs a full source checkout (run from infrastructure/ with a sibling front/)."
  fi
fi
ok "Mode: $MODE"

# --- 4b. resource profile -----------------------------------------------------
# Memory limits sized to what Docker can use: small (about 4 GB), medium (8 GB),
# large (16 GB or more). METRIQUEE_PROFILE=small|medium|large overrides the guess.
DOCKER_MEM_BYTES="$(docker info --format '{{.MemTotal}}' 2>/dev/null || echo 0)"
DOCKER_MEM_GB=$(( ${DOCKER_MEM_BYTES:-0} / 1024 / 1024 / 1024 ))
if [ -n "${METRIQUEE_PROFILE:-}" ]; then PROFILE="$METRIQUEE_PROFILE"
elif [ "$DOCKER_MEM_GB" -ge 14 ]; then PROFILE=large
elif [ "$DOCKER_MEM_GB" -ge 7 ] || [ "$DOCKER_MEM_GB" -eq 0 ]; then PROFILE=medium
else PROFILE=small; fi
case "$PROFILE" in
  small)  ES_HEAP=512m; ES_MEM_LIMIT=1280m; MONGO_CACHE_GB=0.25; MONGO_MEM_LIMIT=768m
          RABBITMQ_MEM_LIMIT=384m; RABBITMQ_WATERMARK=200MiB
          INGEST_MEM_LIMIT=256m; WORKER_MEM_LIMIT=384m; QUERY_MEM_LIMIT=384m; DASHBOARD_MEM_LIMIT=64m ;;
  medium) ES_HEAP=1g; ES_MEM_LIMIT=2g; MONGO_CACHE_GB=1; MONGO_MEM_LIMIT=2g
          RABBITMQ_MEM_LIMIT=512m; RABBITMQ_WATERMARK=300MiB
          INGEST_MEM_LIMIT=384m; WORKER_MEM_LIMIT=768m; QUERY_MEM_LIMIT=768m; DASHBOARD_MEM_LIMIT=64m ;;
  large)  ES_HEAP=3g; ES_MEM_LIMIT=5g; MONGO_CACHE_GB=2.5; MONGO_MEM_LIMIT=4g
          RABBITMQ_MEM_LIMIT=1g; RABBITMQ_WATERMARK=600MiB
          INGEST_MEM_LIMIT=512m; WORKER_MEM_LIMIT=1g; QUERY_MEM_LIMIT=1g; DASHBOARD_MEM_LIMIT=128m ;;
  *) die "METRIQUEE_PROFILE must be small, medium or large." ;;
esac
ok "Resource profile: $PROFILE (Docker can use ${DOCKER_MEM_GB} GB)"

# --- 5. credentials ---------------------------------------------------------
echo
# There are no default passwords: each one is generated, and in manual mode the
# generated value is what pressing Enter keeps.
choose CRED_CHOICE "How should credentials be set?" 1 \
  "Generate strong random passwords" \
  "Enter them manually (Enter keeps a generated password)"

MONGO_USER=root
RABBITMQ_USER=admin
MONGO_EXPRESS_USER=admin
MONGO_PASSWORD="$(gen_pass)"; RABBITMQ_PASSWORD="$(gen_pass)"
ELASTIC_PASSWORD="$(gen_pass)"; KIBANA_PASSWORD="$(gen_pass)"
ES_WRITER_PASSWORD="$(gen_pass)"; ES_READER_PASSWORD="$(gen_pass)"
MONGO_EXPRESS_PASSWORD="$(gen_pass)"
# Encrypts stored alert secrets; never asked for, always generated.
if command -v openssl >/dev/null 2>&1; then SECRETS_ENCRYPTION_KEY="$(openssl rand -hex 32)"
else SECRETS_ENCRYPTION_KEY="$(od -An -tx1 -N32 /dev/urandom | tr -d ' \n')"; fi

case "$CRED_CHOICE" in
  2)
    ask MONGO_USER       "MongoDB username"        "$MONGO_USER"
    ask MONGO_PASSWORD   "MongoDB password (URL-safe: letters/digits)" "$MONGO_PASSWORD"
    ask RABBITMQ_USER    "RabbitMQ username"       "$RABBITMQ_USER"
    ask RABBITMQ_PASSWORD "RabbitMQ password"      "$RABBITMQ_PASSWORD"
    ask ELASTIC_PASSWORD "Elasticsearch 'elastic' password" "$ELASTIC_PASSWORD"
    ask ES_WRITER_PASSWORD "Elasticsearch metriquee_writer password" "$ES_WRITER_PASSWORD"
    ask ES_READER_PASSWORD "Elasticsearch metriquee_reader password" "$ES_READER_PASSWORD"
    ;;
  *)
    ok "Generated strong random passwords."
    ;;
esac

# --- 6. host + ports --------------------------------------------------------
echo
ask PUBLIC_HOST "Public hostname/IP the browser will use to reach this server" "localhost"

METRIQUEE_PORT=8380; INGEST_API_PORT=5000; QUERY_API_PORT=5001
ELASTIC_HTTP_PORT=9200; ELASTIC_TRANSPORT_PORT=9300
RABBITMQ_AMQP_PORT=5672; RABBITMQ_MGMT_PORT=15672; MONGO_PORT=27017
KIBANA_PORT=5601; MONGO_EXPRESS_PORT=8081; NPM_ADMIN_PORT=81; NPM_HTTP_PORT=8090; NPM_HTTPS_PORT=443

if ask _CUSTOM "Customize host ports? (y/N)" "N"; [ "${_CUSTOM:0:1}" = "y" ] || [ "${_CUSTOM:0:1}" = "Y" ]; then
  ask METRIQUEE_PORT "Metriquee port (dashboard, /api and /ingest)" "$METRIQUEE_PORT"
fi

# PUBLIC_HOST is only used for the summary below. No URL settings go into .env:
# one port serves the dashboard, the Query API (/api) and ingest (/ingest), and
# the Query API derives the ingest URL from the address the operator opened, so
# it is right from wherever you open it.

# --- 7. write .env ----------------------------------------------------------
if [ -f .env ]; then
  ask _OVR ".env already exists — overwrite? (y/N)" "N"
  case "${_OVR:0:1}" in y|Y) : ;; *) warn "Keeping existing .env."; SKIP_ENV=1 ;; esac
fi
if [ "${SKIP_ENV:-0}" != 1 ]; then
  cat > .env <<EOF
# Generated by install.sh on $(date)

# Release to run. Upgrade by changing this line, then:
#   $DC pull && $DC up -d
METRIQUEE_VERSION=${VERSION}

MONGO_USER=${MONGO_USER}
MONGO_PASSWORD=${MONGO_PASSWORD}
RABBITMQ_USER=${RABBITMQ_USER}
RABBITMQ_PASSWORD=${RABBITMQ_PASSWORD}
ELASTIC_PASSWORD=${ELASTIC_PASSWORD}
ES_WRITER_PASSWORD=${ES_WRITER_PASSWORD}
ES_READER_PASSWORD=${ES_READER_PASSWORD}
# Encrypts stored alert secrets. Back it up with the data: without it they cannot be read.
SECRETS_ENCRYPTION_KEY=${SECRETS_ENCRYPTION_KEY}

# Memory: the ${PROFILE} profile (see .env.example for the others). Change any value, then
#   $DC up -d
ES_HEAP=${ES_HEAP}
ES_MEM_LIMIT=${ES_MEM_LIMIT}
MONGO_CACHE_GB=${MONGO_CACHE_GB}
MONGO_MEM_LIMIT=${MONGO_MEM_LIMIT}
RABBITMQ_MEM_LIMIT=${RABBITMQ_MEM_LIMIT}
RABBITMQ_WATERMARK=${RABBITMQ_WATERMARK}
INGEST_MEM_LIMIT=${INGEST_MEM_LIMIT}
WORKER_MEM_LIMIT=${WORKER_MEM_LIMIT}
QUERY_MEM_LIMIT=${QUERY_MEM_LIMIT}
DASHBOARD_MEM_LIMIT=${DASHBOARD_MEM_LIMIT}
# Batches one worker processes in parallel (0 = one per CPU core).
WORKER_CONCURRENCY=0

# The one published port: dashboard at /, Query API at /api, ingest at /ingest.
METRIQUEE_PORT=${METRIQUEE_PORT}

# Development overlay only (docker-compose.dev.yml)
INGEST_API_PORT=${INGEST_API_PORT}
QUERY_API_PORT=${QUERY_API_PORT}
ELASTIC_HTTP_PORT=${ELASTIC_HTTP_PORT}
ELASTIC_TRANSPORT_PORT=${ELASTIC_TRANSPORT_PORT}
RABBITMQ_AMQP_PORT=${RABBITMQ_AMQP_PORT}
RABBITMQ_MGMT_PORT=${RABBITMQ_MGMT_PORT}
MONGO_PORT=${MONGO_PORT}

KIBANA_PORT=${KIBANA_PORT}
KIBANA_PASSWORD=${KIBANA_PASSWORD}
MONGO_EXPRESS_PORT=${MONGO_EXPRESS_PORT}
MONGO_EXPRESS_USER=${MONGO_EXPRESS_USER}
MONGO_EXPRESS_PASSWORD=${MONGO_EXPRESS_PASSWORD}
NPM_ADMIN_PORT=${NPM_ADMIN_PORT}
NPM_HTTP_PORT=${NPM_HTTP_PORT}
NPM_HTTPS_PORT=${NPM_HTTPS_PORT}
EOF
  ok "Wrote $(pwd)/.env"
else
  # An existing .env may predate version pinning, or pin an older release than
  # the one being installed. Either way the stack would come up on the wrong
  # images without a word, so say so rather than fixing it behind their back.
  EXISTING_VERSION="$(sed -n 's/^METRIQUEE_VERSION=//p' .env | head -n1)"
  if [ -z "$EXISTING_VERSION" ]; then
    warn "Existing .env has no METRIQUEE_VERSION; add 'METRIQUEE_VERSION=${VERSION}' to run this release."
  elif [ "$EXISTING_VERSION" != "$VERSION" ]; then
    warn "Existing .env pins METRIQUEE_VERSION=${EXISTING_VERSION}; that is what will run, not ${VERSION}."
  fi
fi

# --- 8. launch --------------------------------------------------------------
echo
if [ "$BUILD_FROM_SOURCE" = 1 ]; then
  info "Building the $MODE stack from source (this takes a few minutes)..."
  $DC "${COMPOSE_FILES[@]}" up -d --build
else
  info "Pulling images..."
  $DC "${COMPOSE_FILES[@]}" pull
  info "Starting the $MODE stack..."
  $DC "${COMPOSE_FILES[@]}" up -d
fi

# --- 9. summary -------------------------------------------------------------
echo
ok "Metriquee ${VERSION} is starting. Endpoints:"
printf '   %-22s %s\n' "Dashboard"        "http://${PUBLIC_HOST}:${METRIQUEE_PORT}"
printf '   %-22s %s\n' "Ingest"           "http://${PUBLIC_HOST}:${METRIQUEE_PORT}/ingest"
if [ "$MODE" = "development" ]; then
  printf '   %-22s %s\n' "Ingest API"    "http://${PUBLIC_HOST}:${INGEST_API_PORT} (direct)"
  printf '   %-22s %s\n' "Query API"     "http://${PUBLIC_HOST}:${QUERY_API_PORT} (direct)"
  printf '   %-22s %s\n' "RabbitMQ UI"   "http://${PUBLIC_HOST}:${RABBITMQ_MGMT_PORT} (${RABBITMQ_USER})"
  printf '   %-22s %s\n' "Kibana"        "http://${PUBLIC_HOST}:${KIBANA_PORT} (elastic)"
  printf '   %-22s %s\n' "mongo-express" "http://${PUBLIC_HOST}:${MONGO_EXPRESS_PORT} (${MONGO_EXPRESS_USER})"
  printf '   %-22s %s\n' "Proxy Manager" "http://${PUBLIC_HOST}:${NPM_ADMIN_PORT} (admin@example.com / changeme)"
fi
echo
info "Open the dashboard, create an operator account, then 'Register app' to get a connection string."
info "Installed in: $(pwd)"
info "Upgrade:  edit METRIQUEE_VERSION in .env, then  $DC ${COMPOSE_FILES[*]} pull && $DC ${COMPOSE_FILES[*]} up -d"
info "Stop:     $DC ${COMPOSE_FILES[*]} down"
info "Backup:   ./backup.sh  (restore: ./restore.sh backups/<archive>; nightly cron in instructions/05-deployment.md)"

# Plain HTTP: session cookies and ingest keys cross the network unencrypted.
case "$PUBLIC_HOST" in
  localhost|127.0.0.1|::1) : ;;
  *)
    echo
    warn "Metriquee is served over plain HTTP on port ${METRIQUEE_PORT}. Anyone on the network path can"
    warn "read sign-in sessions and ingest keys. For anything beyond a trusted LAN, put an HTTPS"
    warn "reverse proxy (Caddy, nginx, Traefik) in front: see instructions/05-deployment.md."
    ;;
esac
