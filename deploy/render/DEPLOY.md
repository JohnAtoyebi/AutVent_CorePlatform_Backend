# Deploy AutVent API on Render + Supabase

Repo: https://github.com/JohnAtoyebi/AutVent_CorePlatform_Backend  
Branch: `ft/updates` (or `master` after merge)

## 1. Connect GitHub

1. Open [Render Dashboard](https://dashboard.render.com)
2. **New** → **Web Service** (or **Blueprint** with `render.yaml`)
3. Connect `JohnAtoyebi/AutVent_CorePlatform_Backend`
4. Settings:
   - **Runtime:** Docker
   - **Dockerfile path:** `./Dockerfile`
   - **Branch:** `ft/updates`
   - **Region:** Frankfurt (near Supabase `eu-west-1`)
   - **Instance:** Starter (or Free if available)

## 2. Environment variables

Set these in Render → Environment (use Supabase **Session pooler** string):

| Key | Notes |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ASPNETCORE_URLS` | `http://+:8080` |
| `ConnectionStrings__CorePlatformDatabase` | Supabase session pooler URI/Npgsql string |
| `Jwt__Key` | long random secret |
| `Cors__Origins__0` | your Next.js URL |
| `App__FrontendBaseUrl` | Next.js URL |
| `App__AutVentLoginUrl` | Next.js URL `/` |
| `App__PasswordResetBaseUrl` | `https://…/reset-password` |
| `Email__Resend__ApiKey` | Resend key |
| `Webhook__SharedSecret` | same as frontend `ORG_WEBHOOK_SECRET` |
| `ClientAddress__SharedSecret` | random, 32+ characters; same as `CLIENT_ADDRESS_SECRET` on the website and admin site |
| `Database__MigrateOnStartup` | `true` |

## 3. Deploy

Click **Deploy**. When live, open `https://YOUR-SERVICE.onrender.com/health`.

## 4. Frontend

```env
API_BASE_URL=https://YOUR-SERVICE.onrender.com
```

Auto-deploys on every push to the connected branch.
