#!/usr/bin/env bash
# =============================================================================
# Metriquee backup (Linux / macOS). Run from this directory (next to .env).
#
#   ./backup.sh
#
# Writes BACKUP_DIR/metriquee-<UTC date-time>.tar.gz holding:
#   mongo.archive.gz   mongodump of the `logging` database, taken while the stack
#                      keeps running (gzip archive)
#   es-repo.tar        the Elasticsearch snapshot repository, with a new snapshot
#                      of the log-events data stream. Snapshots are incremental:
#                      the repository (in its own volume) shares unchanged data
#                      between snapshots, so each new one adds only what changed
#   env                a copy of .env (holds SECRETS_ENCRYPTION_KEY, without
#                      which stored alert channel secrets cannot be read)
#   manifest           version, time and snapshot name
#
# Only the newest BACKUP_KEEP archives (default 7) and Elasticsearch snapshots
# are kept; older ones are deleted. The archive contains secrets: it is written
# readable by its owner only. Keep copies off this machine.
#
# Settings (from .env or the environment):
#   BACKUP_DIR   where archives go (default ./backups)
#   BACKUP_KEEP  how many to keep (default 7)
#
# Nightly at 02:30 with cron (crontab -e):
#   30 2 * * * cd /opt/metriquee && ./backup.sh >> backups/backup.log 2>&1
# =============================================================================
set -euo pipefail
cd "$(dirname "$0")"

die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }
info() { printf '==> %s\n' "$*"; }

[ -f .env ] || die "No .env here. Run this script from the directory that holds docker-compose.yml and .env."
env_value() { # env_value KEY DEFAULT: the environment wins over .env
  local key=$1 def=$2 val
  val=$(printenv "$key" 2>/dev/null || true)
  if [ -z "$val" ]; then
    val=$(grep -E "^${key}=" .env | tail -n 1 | cut -d= -f2- | tr -d '\r' || true)
  fi
  printf '%s' "${val:-$def}"
}

if docker compose version >/dev/null 2>&1; then DC=(docker compose); \
elif command -v docker-compose >/dev/null 2>&1; then DC=(docker-compose); \
else die "Docker Compose is required."; fi

BACKUP_DIR=$(env_value BACKUP_DIR ./backups)
BACKUP_KEEP=$(env_value BACKUP_KEEP 7)
MONGO_USER=$(env_value MONGO_USER root)
MONGO_PASSWORD=$(env_value MONGO_PASSWORD "")
ELASTIC_PASSWORD=$(env_value ELASTIC_PASSWORD "")
VERSION=$(env_value METRIQUEE_VERSION latest)
[ -n "$MONGO_PASSWORD" ] && [ -n "$ELASTIC_PASSWORD" ] || die "MONGO_PASSWORD and ELASTIC_PASSWORD must be set in .env."
case "$BACKUP_KEEP" in ''|*[!0-9]*) die "BACKUP_KEEP must be a number." ;; esac
[ "$BACKUP_KEEP" -ge 1 ] || die "BACKUP_KEEP must be at least 1."

STAMP=$(date -u +%Y%m%d-%H%M%S)
NAME="metriquee-${STAMP}"
SNAPSHOT="metriquee-$(printf '%s' "$STAMP" | tr '[:upper:]' '[:lower:]')"
REPO_PATH=/usr/share/elasticsearch/backup
mkdir -p "$BACKUP_DIR"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
umask 077

es() { # es METHOD PATH [BODY]: Elasticsearch API through the container (no published port needed)
  "${DC[@]}" exec -T -e "ES_AUTH=elastic:${ELASTIC_PASSWORD}" elasticsearch \
    sh -c 'curl -fsS -u "$ES_AUTH" -X "$1" "http://localhost:9200/$2" -H "Content-Type: application/json" ${3:+-d "$3"}' \
    sh "$1" "$2" "${3:-}"
}

info "Dumping MongoDB (database logging)"
"${DC[@]}" exec -T -e "MONGO_PASSWORD=${MONGO_PASSWORD}" mongo \
  sh -c 'mongodump --quiet --username "$1" --password "$MONGO_PASSWORD" --authenticationDatabase admin --db logging --archive --gzip' \
  sh "$MONGO_USER" > "$WORK/mongo.archive.gz"

info "Taking Elasticsearch snapshot ${SNAPSHOT}"
# The repository volume is created root-owned; Elasticsearch runs as uid 1000.
"${DC[@]}" exec -T -u 0 elasticsearch chown 1000:0 "$REPO_PATH"
es PUT _snapshot/metriquee "{\"type\":\"fs\",\"settings\":{\"location\":\"${REPO_PATH}\"}}" > /dev/null
es PUT "_snapshot/metriquee/${SNAPSHOT}?wait_for_completion=true" \
  '{"indices":"log-events","include_global_state":false,"ignore_unavailable":true}' > "$WORK/snapshot.json"
grep -q '"state":"SUCCESS"' "$WORK/snapshot.json" || die "Elasticsearch snapshot did not succeed: $(cat "$WORK/snapshot.json")"
rm "$WORK/snapshot.json"
"${DC[@]}" exec -T elasticsearch tar -C "$REPO_PATH" -cf - . > "$WORK/es-repo.tar"

cp .env "$WORK/env"
printf 'version=%s\ncreated=%s\nsnapshot=%s\n' "$VERSION" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$SNAPSHOT" > "$WORK/manifest"

ARCHIVE="${BACKUP_DIR}/${NAME}.tar.gz"
tar -C "$WORK" -czf "$ARCHIVE" manifest env mongo.archive.gz es-repo.tar
chmod 600 "$ARCHIVE"
info "Wrote ${ARCHIVE} ($(du -h "$ARCHIVE" | cut -f1))"

# --- rotation ---------------------------------------------------------------
mapfile -t OLD < <(ls -1 "$BACKUP_DIR"/metriquee-*.tar.gz 2>/dev/null | sort -r | tail -n +"$((BACKUP_KEEP + 1))")
for f in "${OLD[@]}"; do
  rm -f -- "$f"
  info "Deleted old backup $(basename "$f")"
done

SNAPSHOTS=$(es GET "_snapshot/metriquee/_all" | grep -o '"snapshot":"[^"]*"' | cut -d'"' -f4 | sort -r)
printf '%s\n' "$SNAPSHOTS" | tail -n +"$((BACKUP_KEEP + 1))" | while read -r old; do
  [ -n "$old" ] || continue
  es DELETE "_snapshot/metriquee/${old}" > /dev/null
  info "Deleted old Elasticsearch snapshot ${old}"
done

info "Backup complete"
