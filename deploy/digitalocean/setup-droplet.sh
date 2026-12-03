#!/usr/bin/env bash
# Run once on a fresh Ubuntu Droplet (22.04/24.04) as root or with sudo.
set -euo pipefail

apt-get update -y
apt-get install -y ca-certificates curl git ufw

# Docker
if ! command -v docker >/dev/null 2>&1; then
  curl -fsSL https://get.docker.com | sh
  systemctl enable --now docker
fi

ufw allow OpenSSH
ufw allow 80/tcp
ufw allow 443/tcp
ufw --force enable

echo
echo "Docker installed. Next:"
echo "  1. Copy deploy/digitalocean to /opt/autvent (git clone or scp)"
echo "  2. cd /opt/autvent/deploy/digitalocean"
echo "  3. cp .env.example .env && nano .env"
echo "  4. Point API_DOMAIN DNS A record to this droplet"
echo "  5. docker compose up -d --build"
echo "  6. curl https://\$API_DOMAIN/health"
