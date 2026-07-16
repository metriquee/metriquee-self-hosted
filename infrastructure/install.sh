#!/usr/bin/env bash
# =============================================================================
# Metriquee installer (Linux / macOS)
#
# One-liner:
#   curl -fsSL https://raw.githubusercontent.com/metriquee/metriquee-infrastructure/main/install.sh | bash
#
# Or download and run:
#   ./install.sh
#
# It checks for Docker + Docker Compose, fetches the project if needed, asks a
# few questions (production vs development, credentials, ports), writes a .env,
# and brings the stack up.
# =============================================================================
set -euo pipefail

INFRA_REPO="https://github.com/metriquee/metriquee-infrastructure.git"
FRONT_REPO="https://github.com/metriquee/metriquee-self-hosted.git"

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
ok "Docker and Compose are ready ($DC)."

# --- 2. locate or fetch the project ----------------------------------------
if [ -f "docker-compose.yml" ] && grep -q "log-tracker-platform" docker-compose.yml 2>/dev/null; then
  PROJECT_DIR="$(pwd)"
  ok "Found Metriquee compose files in $(pwd)."
else
  info "Project files not found here — fetching from GitHub."
  command -v git >/dev/null 2>&1 || die "git is required to fetch the project. Install git and re-run, or run this script from a checkout."
  TARGET="${METRIQUEE_DIR:-metriquee}"
  mkdir -p "$TARGET"
  [ -d "$TARGET/infrastructure/.git" ] || git clone --depth 1 "$INFRA_REPO" "$TARGET/infrastructure"
  [ -d "$TARGET/front/.git" ] || git clone --depth 1 "$FRONT_REPO" "$TARGET/front"
  PROJECT_DIR="$TARGET/infrastructure"
  ok "Cloned into $TARGET/."
fi
cd "$PROJECT_DIR"

# Can we build from source, or must we rely on prebuilt images?
if [ -f "Metriquee.CollectorApi/Dockerfile" ] && [ -f "../front/Dockerfile" ]; then
  BUILD_FLAG="--build"
else
  BUILD_FLAG=""
  warn "Source not fully present — will start without building (requires prebuilt images)."
fi

# --- 3. mode ----------------------------------------------------------------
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
ok "Mode: $MODE"

# --- 4. credentials ---------------------------------------------------------
echo
choose CRED_CHOICE "How should credentials be set?" 2 \
  "Keep built-in dev defaults (NOT for production)" \
  "Generate strong random passwords" \
  "Enter them manually"

# defaults
MONGO_USER=root;        MONGO_PASSWORD=rootpassword
RABBITMQ_USER=admin;    RABBITMQ_PASSWORD=admin
MINIO_USER=minioadmin;  MINIO_PASSWORD=minioadmin
ELASTIC_PASSWORD=ela_pass
ES_APP_USER=log_tracker; ES_APP_PASSWORD=log_tracker
KIBANA_PASSWORD=kibana_pass
MONGO_EXPRESS_USER=admin; MONGO_EXPRESS_PASSWORD=admin

case "$CRED_CHOICE" in
  2)
    MONGO_PASSWORD="$(gen_pass)"; RABBITMQ_PASSWORD="$(gen_pass)"; MINIO_PASSWORD="$(gen_pass)"
    ELASTIC_PASSWORD="$(gen_pass)"; ES_APP_PASSWORD="$(gen_pass)"; KIBANA_PASSWORD="$(gen_pass)"
    MONGO_EXPRESS_PASSWORD="$(gen_pass)"
    ok "Generated strong random passwords."
    ;;
  3)
    ask MONGO_USER       "MongoDB username"        "$MONGO_USER"
    ask MONGO_PASSWORD   "MongoDB password (URL-safe: letters/digits)" "$MONGO_PASSWORD"
    ask RABBITMQ_USER    "RabbitMQ username"       "$RABBITMQ_USER"
    ask RABBITMQ_PASSWORD "RabbitMQ password"      "$RABBITMQ_PASSWORD"
    ask MINIO_USER       "MinIO username"          "$MINIO_USER"
    ask MINIO_PASSWORD   "MinIO password"          "$MINIO_PASSWORD"
    ask ELASTIC_PASSWORD "Elasticsearch 'elastic' password" "$ELASTIC_PASSWORD"
    ask ES_APP_PASSWORD  "Elasticsearch app-user password"  "$ES_APP_PASSWORD"
    ;;
  *)
    warn "Using built-in dev default credentials."
    ;;
esac

# --- 5. host + ports --------------------------------------------------------
echo
ask PUBLIC_HOST "Public hostname/IP the browser will use to reach this server" "localhost"

COLLECTOR_PORT=5000; QUERY_API_PORT=5001; DASHBOARD_PORT=3000; INGEST_PORT=8080
ELASTIC_HTTP_PORT=9200; ELASTIC_TRANSPORT_PORT=9300
RABBITMQ_AMQP_PORT=5672; RABBITMQ_MGMT_PORT=15672; MONGO_PORT=27017
MINIO_API_PORT=9000; MINIO_CONSOLE_PORT=9001
KIBANA_PORT=5601; MONGO_EXPRESS_PORT=8081; NPM_ADMIN_PORT=81; NPM_HTTP_PORT=8090; NPM_HTTPS_PORT=443

if ask _CUSTOM "Customize host ports? (y/N)" "N"; [ "${_CUSTOM:0:1}" = "y" ] || [ "${_CUSTOM:0:1}" = "Y" ]; then
  ask DASHBOARD_PORT "Dashboard port"      "$DASHBOARD_PORT"
  ask QUERY_API_PORT "Query API port"      "$QUERY_API_PORT"
  ask COLLECTOR_PORT "Collector ingest port" "$COLLECTOR_PORT"
fi

# Production has no bundled proxy — apps ingest straight to the collector.
INGEST_BASE_URL="http://${PUBLIC_HOST}:${COLLECTOR_PORT}"
DASHBOARD_QUERY_API_BASE="http://${PUBLIC_HOST}:${QUERY_API_PORT}"
CORS_ORIGIN_0="http://${PUBLIC_HOST}:${DASHBOARD_PORT}"
CORS_ORIGIN_1="http://localhost:5173"

# --- 6. write .env ----------------------------------------------------------
if [ -f .env ]; then
  ask _OVR ".env already exists — overwrite? (y/N)" "N"
  case "${_OVR:0:1}" in y|Y) : ;; *) warn "Keeping existing .env."; SKIP_ENV=1 ;; esac
fi
if [ "${SKIP_ENV:-0}" != 1 ]; then
  cat > .env <<EOF
# Generated by install.sh on $(date)
MONGO_USER=${MONGO_USER}
MONGO_PASSWORD=${MONGO_PASSWORD}
RABBITMQ_USER=${RABBITMQ_USER}
RABBITMQ_PASSWORD=${RABBITMQ_PASSWORD}
MINIO_USER=${MINIO_USER}
MINIO_PASSWORD=${MINIO_PASSWORD}
ELASTIC_PASSWORD=${ELASTIC_PASSWORD}
ES_APP_USER=${ES_APP_USER}
ES_APP_PASSWORD=${ES_APP_PASSWORD}
ES_JAVA_OPTS=-Xms512m -Xmx512m

INGEST_BASE_URL=${INGEST_BASE_URL}
DASHBOARD_QUERY_API_BASE=${DASHBOARD_QUERY_API_BASE}
CORS_ORIGIN_0=${CORS_ORIGIN_0}
CORS_ORIGIN_1=${CORS_ORIGIN_1}

COLLECTOR_PORT=${COLLECTOR_PORT}
QUERY_API_PORT=${QUERY_API_PORT}
DASHBOARD_PORT=${DASHBOARD_PORT}
INGEST_PORT=${INGEST_PORT}
ELASTIC_HTTP_PORT=${ELASTIC_HTTP_PORT}
ELASTIC_TRANSPORT_PORT=${ELASTIC_TRANSPORT_PORT}
RABBITMQ_AMQP_PORT=${RABBITMQ_AMQP_PORT}
RABBITMQ_MGMT_PORT=${RABBITMQ_MGMT_PORT}
MONGO_PORT=${MONGO_PORT}
MINIO_API_PORT=${MINIO_API_PORT}
MINIO_CONSOLE_PORT=${MINIO_CONSOLE_PORT}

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
fi

# --- 7. launch --------------------------------------------------------------
echo
info "Starting the $MODE stack..."
echo "    $DC ${COMPOSE_FILES[*]} up -d ${BUILD_FLAG}"
# shellcheck disable=SC2086
$DC "${COMPOSE_FILES[@]}" up -d $BUILD_FLAG

# --- 8. summary -------------------------------------------------------------
echo
ok "Metriquee is starting. Endpoints:"
printf '   %-22s %s\n' "Dashboard"        "http://${PUBLIC_HOST}:${DASHBOARD_PORT}"
printf '   %-22s %s\n' "Collector ingest" "http://${PUBLIC_HOST}:${COLLECTOR_PORT}"
printf '   %-22s %s\n' "Query API"        "http://${PUBLIC_HOST}:${QUERY_API_PORT}"
printf '   %-22s %s\n' "RabbitMQ UI"      "http://${PUBLIC_HOST}:${RABBITMQ_MGMT_PORT} (${RABBITMQ_USER})"
printf '   %-22s %s\n' "MinIO console"    "http://${PUBLIC_HOST}:${MINIO_CONSOLE_PORT} (${MINIO_USER})"
if [ "$MODE" = "development" ]; then
  printf '   %-22s %s\n' "nginx proxy"   "http://${PUBLIC_HOST}:${INGEST_PORT} -> collector"
  printf '   %-22s %s\n' "Kibana"        "http://${PUBLIC_HOST}:${KIBANA_PORT} (elastic)"
  printf '   %-22s %s\n' "mongo-express" "http://${PUBLIC_HOST}:${MONGO_EXPRESS_PORT} (${MONGO_EXPRESS_USER})"
  printf '   %-22s %s\n' "Proxy Manager" "http://${PUBLIC_HOST}:${NPM_ADMIN_PORT} (admin@example.com / changeme)"
fi
echo
info "Open the dashboard, create an operator account, then 'Register app' to get a connection string."
info "Stop with:  $DC ${COMPOSE_FILES[*]} down"
