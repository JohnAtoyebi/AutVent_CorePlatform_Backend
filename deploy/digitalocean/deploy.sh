#!/usr/bin/env bash
# On the droplet: pull latest from GitHub and rebuild.
# Usage: /opt/autvent/deploy/digitalocean/deploy.sh
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"

BRANCH="${DEPLOY_BRANCH:-ft/updates}"

echo "==> Fetching $BRANCH"
git fetch origin "$BRANCH"
git checkout "$BRANCH"
git pull --ff-only origin "$BRANCH"

cd "$ROOT/deploy/digitalocean"

if [[ ! -f .env ]]; then
  echo "Missing .env — copy .env.example to .env and fill secrets first."
  exit 1
fi

echo "==> Building and restarting"
docker compose up -d --build

echo "==> Done"
docker compose ps
