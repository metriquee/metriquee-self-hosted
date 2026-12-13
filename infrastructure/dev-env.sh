#!/usr/bin/env bash
# =============================================================================
# Metriquee — create a local development .env with random passwords
#
#   ./dev-env.sh            # writes .env next to this script (refuses to overwrite)
#   ./dev-env.sh --force    # replaces an existing .env
#
# The compose files have no default passwords, so the stack does not start
# without a .env. This copies .env.example and fills every empty *_PASSWORD
# with a random URL-safe value. For a real deployment use install.sh instead.
# =============================================================================
set -euo pipefail

cd "$(dirname "$0")"

if [ -f .env ] && [ "${1:-}" != "--force" ]; then
  echo ".env already exists. Re-run with --force to replace it." >&2
  exit 1
fi

gen_key() {
  if command -v openssl >/dev/null 2>&1; then openssl rand -hex 32
  else od -An -tx1 -N32 /dev/urandom | tr -d ' \n'; fi
}

gen_pass() {
  if command -v openssl >/dev/null 2>&1; then openssl rand -hex 16
  else LC_ALL=C tr -dc 'A-Za-z0-9' < /dev/urandom | head -c 32; fi
}

tmp="$(mktemp)"
while IFS= read -r line || [ -n "$line" ]; do
  line="${line%$'\r'}"
  if [[ "$line" =~ ^([A-Z_]*PASSWORD)=$ ]]; then
    printf '%s=%s\n' "${BASH_REMATCH[1]}" "$(gen_pass)" >> "$tmp"
  elif [[ "$line" =~ ^([A-Z_]*_KEY)=$ ]]; then
    printf '%s=%s\n' "${BASH_REMATCH[1]}" "$(gen_key)" >> "$tmp"
  else
    printf '%s\n' "$line" >> "$tmp"
  fi
done < .env.example
mv "$tmp" .env
chmod 600 .env

echo "Wrote $(pwd)/.env with random passwords."
echo "Start the dev stack:"
echo "  docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d"
