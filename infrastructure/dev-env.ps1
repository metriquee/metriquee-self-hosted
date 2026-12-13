# =============================================================================
# Metriquee — create a local development .env with random passwords
#
#   .\dev-env.ps1            # writes .env next to this script (refuses to overwrite)
#   .\dev-env.ps1 -Force     # replaces an existing .env
#
# The compose files have no default passwords, so the stack does not start
# without a .env. This copies .env.example and fills every empty *_PASSWORD
# with a random URL-safe value. For a real deployment use install.ps1 instead.
# =============================================================================
param([switch]$Force)
$ErrorActionPreference = 'Stop'

Set-Location $PSScriptRoot

if ((Test-Path '.env') -and -not $Force) {
  Write-Error '.env already exists. Re-run with -Force to replace it.'
  exit 1
}

function New-DevPassword([int]$size = 16) {
  $bytes = New-Object byte[] $size
  [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
  return [System.BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
}

$lines = Get-Content '.env.example' | ForEach-Object {
  if ($_ -cmatch '^([A-Z_]*PASSWORD)=$') { "$($Matches[1])=$(New-DevPassword)" }
  elseif ($_ -cmatch '^([A-Z_]*_KEY)=$') { "$($Matches[1])=$(New-DevPassword 32)" }
  else { $_ }
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path (Get-Location) '.env'), ($lines -join "`n") + "`n", $utf8)

Write-Host "Wrote $((Join-Path (Get-Location) '.env')) with random passwords."
Write-Host 'Start the dev stack:'
Write-Host '  docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d'
