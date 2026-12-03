# Deploy AutVent API on DigitalOcean + Supabase (via GitHub)

Cheapest path: **Droplet + Docker + Caddy**, code from **GitHub**. Supabase stays the database.

Repo: https://github.com/JohnAtoyebi/AutVent_CorePlatform_Backend  
Deploy branch (default): `ft/updates`

## 1. Push code to GitHub

From your machine (repo root):

```powershell
git push -u origin ft/updates
```

## 2. Create the Droplet

DigitalOcean → **Create** → **Droplets**:

| Setting | Value |
|---|---|
| Region | AMS/FRA (near Supabase `eu-west-1`) |
| Image | Ubuntu 24.04 LTS |
| Size | Basic **$12** (2 GB) |
| Auth | SSH key |
| Hostname | `autvent-api` |

Note the **public IP**.

## 3. DNS

**A record:** `api.yourdomain.com` → droplet IP

## 4. Install Docker + clone repo on the Droplet

```bash
ssh root@YOUR_DROPLET_IP

curl -fsSL https://get.docker.com | sh
ufw allow OpenSSH && ufw allow 80 && ufw allow 443 && ufw --force enable

git clone -b ft/updates https://github.com/JohnAtoyebi/AutVent_CorePlatform_Backend.git /opt/autvent
cd /opt/autvent/deploy/digitalocean
cp .env.example .env
nano .env   # API_DOMAIN, Supabase session pooler, Jwt, Cors, Resend, Webhook

chmod +x setup-droplet.sh deploy.sh
docker compose up -d --build
```

## 5. Verify

```bash
curl https://api.yourdomain.com/health
docker compose -f /opt/autvent/deploy/digitalocean/docker-compose.yml logs -f api
```

Frontend:

```env
API_BASE_URL=https://api.yourdomain.com
```

## 6. Later updates (connect = git pull)

On the droplet:

```bash
/opt/autvent/deploy/digitalocean/deploy.sh
```

Or:

```bash
cd /opt/autvent && git pull && cd deploy/digitalocean && docker compose up -d --build
```

## Optional: App Platform

Use `.do/app.yaml` (managed, usually costs more). Connect the same GitHub repo in the DO UI.
