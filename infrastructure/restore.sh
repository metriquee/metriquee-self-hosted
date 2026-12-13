#!/usr/bin/env bash
# =============================================================================
# Metriquee restore (Linux / macOS). Run from this directory (next to .env).
#
#   ./restore.sh backups/metriquee-20261213-023000.tar.gz
#
# Restores an archive written by backup.sh, replacing what is there now:
#   1. stops the Metriquee services (storage services keep running)
#   2. MongoDB: the `logging` database is replaced by the dump
#   3. Elasticsearch: the snapshot repository is replaced by the archived one
#      and the log-events data stream is restored from its snapshot
#   4. .env: if the archived one differs, asks before taking it over (the current
#      one is kept as .env.before-restore). The storage passwords (MongoDB,
#      RabbitMQ, Elasticsearch) stay as they are on this machine, because they
#      live in this machine's volumes; everything else, SECRETS_ENCRYPTION_KEY
#      above all (without it stored alert channel secrets cannot be read), comes
#      from the backup
#   5. starts the stack and waits until every service is healthy
#
# Restore onto the same Metriquee version the backup was taken with (shown
# before anything changes). Add --yes to skip the questions (the .env is then
# replaced too).
# =============================================================================
set -euo pipefail

die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }
info() { printf '==> %s\n' "$*"; }

ARCHIVE=""; YES=0
for a in "$@"; do
  case "$a" in
    --yes|-y) YES=1 ;;
    -*) die "Unknown option $a" ;;
    *) ARCHIVE=$a ;;
  esac
done
[ -n "$ARCHIVE" ] || die "Usage: ./restore.sh <backup archive> [--yes]"
[ -f "$ARCHIVE" ] || die "No such file: $ARCHIVE"
ARCHIVE="$(cd "$(dirname "$ARCHIVE")" && pwd)/$(basename "$ARCHIVE")"
cd "$(dirname "$0")"
[ -f .env ] || die "No .env here. Run this script from the directory that holds docker-compose.yml and .env."

if docker compose version >/dev/null 2>&1; then DC=(docker compose); \
elif command -v docker-compose >/dev/null 2>&1; then DC=(docker-compose); \
else die "Docker Compose is required."; fi

confirm() { # confirm "question": true on yes
  [ "$YES" = 1 ] && return 0
  local answer=""
  printf '%s [y/N]: ' "$1" > /dev/tty
  read -r answer < /dev/tty || true
  case "$answer" in y|Y|yes|YES) return 0 ;; *) return 1 ;; esac
}

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
umask 077
tar -C "$WORK" -xzf "$ARCHIVE"
for f in manifest env mongo.archive.gz es-repo.tar; do
  [ -f "$WORK/$f" ] || die "$ARCHIVE is not a Metriquee backup (no $f)."
done
SNAPSHOT=$(grep '^snapshot=' "$WORK/manifest" | cut -d= -f2-)
info "Backup: $(tr '\n' ' ' < "$WORK/manifest")"
confirm "Replace ALL current Metriquee data with this backup?" || die "Cancelled; nothing was changed."

# The archived .env decides the passwords the restored data needs; ask now, before anything stops.
USE_ENV=0
if ! cmp -s "$WORK/env" .env; then
  if confirm "The backup's .env differs from the current one. Replace .env (the current one is kept as .env.before-restore)?"; then
    USE_ENV=1
  fi
fi

env_value() { # env_value FILE KEY DEFAULT
  local val
  val=$(grep -E "^${2}=" "$1" | tail -n 1 | cut -d= -f2- | tr -d '\r' || true)
  printf '%s' "${val:-$3}"
}
MONGO_USER=$(env_value .env MONGO_USER root)
MONGO_PASSWORD=$(env_value .env MONGO_PASSWORD "")
ELASTIC_PASSWORD=$(env_value .env ELASTIC_PASSWORD "")
REPO_PATH=/usr/share/elasticsearch/backup

info "Stopping the Metriquee services"
"${DC[@]}" stop dashboard query-api ingest-api worker-service >/dev/null 2>&1 || true
"${DC[@]}" up -d --wait mongo elasticsearch

es() { # es METHOD PATH [BODY]
  "${DC[@]}" exec -T -e "ES_AUTH=elastic:${ELASTIC_PASSWORD}" elasticsearch \
    sh -c 'curl -fsS -u "$ES_AUTH" -X "$1" "http://localhost:9200/$2" -H "Content-Type: application/json" ${3:+-d "$3"}' \
    sh "$1" "$2" "${3:-}"
}

info "Restoring MongoDB"
# Drop the database first: collections created after the backup must not survive the restore.
"${DC[@]}" exec -T -e "MONGO_PASSWORD=${MONGO_PASSWORD}" mongo \
  sh -c 'mongosh --quiet --username "$1" --password "$MONGO_PASSWORD" --authenticationDatabase admin logging --eval "db.dropDatabase()" > /dev/null' \
  sh "$MONGO_USER"
"${DC[@]}" exec -T -e "MONGO_PASSWORD=${MONGO_PASSWORD}" mongo \
  sh -c 'mongorestore --quiet --username "$1" --password "$MONGO_PASSWORD" --authenticationDatabase admin --nsInclude "logging.*" --archive --gzip' \
  sh "$MONGO_USER" < "$WORK/mongo.archive.gz"

info "Restoring Elasticsearch snapshot ${SNAPSHOT}"
"${DC[@]}" exec -T -u 0 elasticsearch sh -c 'rm -rf "$1"/* && chown 1000:0 "$1"' sh "$REPO_PATH"
"${DC[@]}" exec -T -u 1000 elasticsearch tar -C "$REPO_PATH" -xf - < "$WORK/es-repo.tar"
es DELETE _snapshot/metriquee >/dev/null 2>&1 || true
es PUT _snapshot/metriquee "{\"type\":\"fs\",\"settings\":{\"location\":\"${REPO_PATH}\"}}" > /dev/null
es DELETE "_data_stream/log-events" >/dev/null 2>&1 || true
es POST "_snapshot/metriquee/${SNAPSHOT}/_restore?wait_for_completion=true" \
  '{"indices":"log-events","include_global_state":false}' > "$WORK/restore.json"
grep -q '"failed":0' "$WORK/restore.json" || die "Elasticsearch restore failed: $(cat "$WORK/restore.json")"

if [ "$USE_ENV" = 1 ]; then
  # The backup's settings, with this machine's storage credentials.
  KEEP='^(MONGO_USER|MONGO_PASSWORD|RABBITMQ_USER|RABBITMQ_PASSWORD|ELASTIC_PASSWORD|ES_WRITER_PASSWORD|ES_READER_PASSWORD|KIBANA_PASSWORD|MONGO_EXPRESS_USER|MONGO_EXPRESS_PASSWORD)='
  { grep -Ev "$KEEP" "$WORK/env" || true; grep -E "$KEEP" .env || true; } > "$WORK/env.merged"
  cp .env .env.before-restore
  cp "$WORK/env.merged" .env
  info "Took over the backup's .env, keeping this machine's storage passwords (previous one in .env.before-restore)"
fi

info "Starting Metriquee"
"${DC[@]}" up -d --wait --wait-timeout 300 || die "Not every service became healthy; check: ${DC[*]} ps"
info "Restore complete"
