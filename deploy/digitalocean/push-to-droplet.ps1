param(
  [Parameter(Mandatory = $true)]
  [string]$DropletIp,

  [string]$User = "root",

  [string]$RemotePath = "/opt/autvent"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")

Write-Host "Uploading backend from $RepoRoot to ${User}@${DropletIp}:$RemotePath"

ssh "${User}@${DropletIp}" "mkdir -p $RemotePath"

scp -r `
  (Join-Path $RepoRoot "Dockerfile") `
  (Join-Path $RepoRoot "AutVent.CorePlatform.Api") `
  (Join-Path $RepoRoot "AutVent.CorePlatform.Application") `
  (Join-Path $RepoRoot "AutVent.CorePlatform.Domain") `
  (Join-Path $RepoRoot "AutVent.CorePlatform.Infrastructure") `
  (Join-Path $RepoRoot "deploy") `
  "${User}@${DropletIp}:${RemotePath}/"

Write-Host @"

Uploaded. On the droplet run:

  cd $RemotePath/deploy/digitalocean
  cp -n .env.example .env
  nano .env
  docker compose up -d --build

"@
