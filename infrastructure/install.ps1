# =============================================================================
# Metriquee installer (Windows / PowerShell)
#
# One-liner (PowerShell):
#   irm https://raw.githubusercontent.com/metriquee/metriquee-infrastructure/main/install.ps1 | iex
#
# Or download and run:
#   ./install.ps1
#
# Checks Docker + Docker Compose, fetches the project if needed, asks a few
# questions (production vs development, credentials, ports), writes a .env,
# and brings the stack up.
# =============================================================================
$ErrorActionPreference = 'Stop'

$InfraRepo = 'https://github.com/metriquee/metriquee-infrastructure.git'
$FrontRepo = 'https://github.com/metriquee/metriquee-self-hosted.git'

function Info($m) { Write-Host "==> $m" -ForegroundColor Cyan }
function Ok($m)   { Write-Host "OK  $m" -ForegroundColor Green }
function Warn($m) { Write-Host "!!  $m" -ForegroundColor Yellow }
function Die($m)  { Write-Host "ERROR: $m" -ForegroundColor Red; exit 1 }

function Read-Default([string]$Prompt, [string]$Default) {
  $v = Read-Host "$Prompt [$Default]"
  if ([string]::IsNullOrWhiteSpace($v)) { return $Default } else { return $v }
}
function Read-Choice([string]$Prompt, [int]$Default, [string[]]$Options) {
  Write-Host $Prompt
  for ($i = 0; $i -lt $Options.Count; $i++) { Write-Host ("  {0}) {1}" -f ($i + 1), $Options[$i]) }
  $v = Read-Host "Choice [$Default]"
  if ([string]::IsNullOrWhiteSpace($v)) { return $Default } else { return [int]$v }
}
function New-Pass {
  $bytes = New-Object 'System.Byte[]' 16
  [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
  return (($bytes | ForEach-Object { $_.ToString('x2') }) -join '')
}

Write-Host 'Metriquee - self-hosted telemetry platform installer' -ForegroundColor White
Write-Host ''

# --- 1. requirements --------------------------------------------------------
Info 'Checking requirements...'
if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
  Die 'Docker is not installed. Install Docker Desktop first: https://docs.docker.com/get-docker/'
}
& docker compose version *> $null
$usePlugin = ($LASTEXITCODE -eq 0)
if (-not $usePlugin) {
  if (-not (Get-Command docker-compose -ErrorAction SilentlyContinue)) {
    Die 'Docker Compose is not available. Install Docker Desktop / the Compose plugin.'
  }
}
& docker info *> $null
if ($LASTEXITCODE -ne 0) { Die 'The Docker daemon is not running. Start Docker Desktop and re-run.' }
Ok 'Docker and Compose are ready.'

function Invoke-Compose([string[]]$ComposeArgs) {
  if ($usePlugin) { & docker compose @ComposeArgs } else { & docker-compose @ComposeArgs }
}

# --- 2. locate or fetch the project ----------------------------------------
$projectDir = $null
if ((Test-Path 'docker-compose.yml') -and (Select-String -Path 'docker-compose.yml' -Pattern 'log-tracker-platform' -Quiet)) {
  $projectDir = (Get-Location).Path
  Ok "Found Metriquee compose files in $projectDir."
}
else {
  Info 'Project files not found here - fetching from GitHub.'
  if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Die 'git is required to fetch the project. Install git and re-run, or run this script from a checkout.'
  }
  $target = if ($env:METRIQUEE_DIR) { $env:METRIQUEE_DIR } else { 'metriquee' }
  New-Item -ItemType Directory -Force -Path $target | Out-Null
  if (-not (Test-Path "$target/infrastructure/.git")) { & git clone --depth 1 $InfraRepo "$target/infrastructure" }
  if (-not (Test-Path "$target/front/.git")) { & git clone --depth 1 $FrontRepo "$target/front" }
  $projectDir = (Resolve-Path "$target/infrastructure").Path
  Ok "Cloned into $target/."
}
Set-Location $projectDir

# Can we build from source?
if ((Test-Path 'Metriquee.CollectorApi/Dockerfile') -and (Test-Path '../front/Dockerfile')) {
  $build = $true
}
else {
  $build = $false
  Warn 'Source not fully present - will start without building (requires prebuilt images).'
}

# --- 3. mode ----------------------------------------------------------------
Write-Host ''
$modeChoice = Read-Choice 'Which stack do you want to run?' 1 @(
  'Production  (core services only)',
  'Development (core services + Kibana, mongo-express, Nginx Proxy Manager)')
if ($modeChoice -eq 2) {
  $composeFiles = @('-f', 'docker-compose.yml', '-f', 'docker-compose.dev.yml'); $mode = 'development'
}
else {
  $composeFiles = @('-f', 'docker-compose.yml'); $mode = 'production'
}
Ok "Mode: $mode"

# --- 4. credentials ---------------------------------------------------------
Write-Host ''
$credChoice = Read-Choice 'How should credentials be set?' 2 @(
  'Keep built-in dev defaults (NOT for production)',
  'Generate strong random passwords',
  'Enter them manually')

$cfg = [ordered]@{
  MONGO_USER = 'root';       MONGO_PASSWORD = 'rootpassword'
  RABBITMQ_USER = 'admin';   RABBITMQ_PASSWORD = 'admin'
  MINIO_USER = 'minioadmin'; MINIO_PASSWORD = 'minioadmin'
  ELASTIC_PASSWORD = 'ela_pass'
  ES_APP_USER = 'log_tracker'; ES_APP_PASSWORD = 'log_tracker'
  KIBANA_PASSWORD = 'kibana_pass'
  MONGO_EXPRESS_USER = 'admin'; MONGO_EXPRESS_PASSWORD = 'admin'
}

switch ($credChoice) {
  2 {
    foreach ($k in @('MONGO_PASSWORD', 'RABBITMQ_PASSWORD', 'MINIO_PASSWORD', 'ELASTIC_PASSWORD', 'ES_APP_PASSWORD', 'KIBANA_PASSWORD', 'MONGO_EXPRESS_PASSWORD')) {
      $cfg[$k] = New-Pass
    }
    Ok 'Generated strong random passwords.'
  }
  3 {
    $cfg.MONGO_USER       = Read-Default 'MongoDB username' $cfg.MONGO_USER
    $cfg.MONGO_PASSWORD   = Read-Default 'MongoDB password (URL-safe: letters/digits)' $cfg.MONGO_PASSWORD
    $cfg.RABBITMQ_USER    = Read-Default 'RabbitMQ username' $cfg.RABBITMQ_USER
    $cfg.RABBITMQ_PASSWORD = Read-Default 'RabbitMQ password' $cfg.RABBITMQ_PASSWORD
    $cfg.MINIO_USER       = Read-Default 'MinIO username' $cfg.MINIO_USER
    $cfg.MINIO_PASSWORD   = Read-Default 'MinIO password' $cfg.MINIO_PASSWORD
    $cfg.ELASTIC_PASSWORD = Read-Default "Elasticsearch 'elastic' password" $cfg.ELASTIC_PASSWORD
    $cfg.ES_APP_PASSWORD  = Read-Default 'Elasticsearch app-user password' $cfg.ES_APP_PASSWORD
  }
  default { Warn 'Using built-in dev default credentials.' }
}

# --- 5. host + ports --------------------------------------------------------
Write-Host ''
$publicHost = Read-Default 'Public hostname/IP the browser will use to reach this server' 'localhost'

$ports = [ordered]@{
  COLLECTOR_PORT = 5000; QUERY_API_PORT = 5001; DASHBOARD_PORT = 3000; INGEST_PORT = 8080
  ELASTIC_HTTP_PORT = 9200; ELASTIC_TRANSPORT_PORT = 9300
  RABBITMQ_AMQP_PORT = 5672; RABBITMQ_MGMT_PORT = 15672; MONGO_PORT = 27017
  MINIO_API_PORT = 9000; MINIO_CONSOLE_PORT = 9001
  KIBANA_PORT = 5601; MONGO_EXPRESS_PORT = 8081; NPM_ADMIN_PORT = 81; NPM_HTTP_PORT = 8090; NPM_HTTPS_PORT = 443
}
$custom = Read-Default 'Customize host ports? (y/N)' 'N'
if ($custom -match '^[Yy]') {
  $ports.DASHBOARD_PORT = [int](Read-Default 'Dashboard port' $ports.DASHBOARD_PORT)
  $ports.QUERY_API_PORT = [int](Read-Default 'Query API port' $ports.QUERY_API_PORT)
  $ports.COLLECTOR_PORT = [int](Read-Default 'Collector ingest port' $ports.COLLECTOR_PORT)
}

# Production has no bundled proxy - apps ingest straight to the collector.
$ingestBaseUrl = "http://${publicHost}:$($ports.COLLECTOR_PORT)"
$dashQueryBase = "http://${publicHost}:$($ports.QUERY_API_PORT)"
$corsOrigin0   = "http://${publicHost}:$($ports.DASHBOARD_PORT)"
$corsOrigin1   = 'http://localhost:5173'

# --- 6. write .env ----------------------------------------------------------
$writeEnv = $true
if (Test-Path '.env') {
  $ovr = Read-Default '.env already exists - overwrite? (y/N)' 'N'
  if ($ovr -notmatch '^[Yy]') { $writeEnv = $false; Warn 'Keeping existing .env.' }
}
if ($writeEnv) {
  $lines = @(
    "# Generated by install.ps1 on $(Get-Date)"
    "MONGO_USER=$($cfg.MONGO_USER)"
    "MONGO_PASSWORD=$($cfg.MONGO_PASSWORD)"
    "RABBITMQ_USER=$($cfg.RABBITMQ_USER)"
    "RABBITMQ_PASSWORD=$($cfg.RABBITMQ_PASSWORD)"
    "MINIO_USER=$($cfg.MINIO_USER)"
    "MINIO_PASSWORD=$($cfg.MINIO_PASSWORD)"
    "ELASTIC_PASSWORD=$($cfg.ELASTIC_PASSWORD)"
    "ES_APP_USER=$($cfg.ES_APP_USER)"
    "ES_APP_PASSWORD=$($cfg.ES_APP_PASSWORD)"
    "ES_JAVA_OPTS=-Xms512m -Xmx512m"
    ""
    "INGEST_BASE_URL=$ingestBaseUrl"
    "DASHBOARD_QUERY_API_BASE=$dashQueryBase"
    "CORS_ORIGIN_0=$corsOrigin0"
    "CORS_ORIGIN_1=$corsOrigin1"
    ""
    "COLLECTOR_PORT=$($ports.COLLECTOR_PORT)"
    "QUERY_API_PORT=$($ports.QUERY_API_PORT)"
    "DASHBOARD_PORT=$($ports.DASHBOARD_PORT)"
    "INGEST_PORT=$($ports.INGEST_PORT)"
    "ELASTIC_HTTP_PORT=$($ports.ELASTIC_HTTP_PORT)"
    "ELASTIC_TRANSPORT_PORT=$($ports.ELASTIC_TRANSPORT_PORT)"
    "RABBITMQ_AMQP_PORT=$($ports.RABBITMQ_AMQP_PORT)"
    "RABBITMQ_MGMT_PORT=$($ports.RABBITMQ_MGMT_PORT)"
    "MONGO_PORT=$($ports.MONGO_PORT)"
    "MINIO_API_PORT=$($ports.MINIO_API_PORT)"
    "MINIO_CONSOLE_PORT=$($ports.MINIO_CONSOLE_PORT)"
    ""
    "KIBANA_PORT=$($ports.KIBANA_PORT)"
    "KIBANA_PASSWORD=$($cfg.KIBANA_PASSWORD)"
    "MONGO_EXPRESS_PORT=$($ports.MONGO_EXPRESS_PORT)"
    "MONGO_EXPRESS_USER=$($cfg.MONGO_EXPRESS_USER)"
    "MONGO_EXPRESS_PASSWORD=$($cfg.MONGO_EXPRESS_PASSWORD)"
    "NPM_ADMIN_PORT=$($ports.NPM_ADMIN_PORT)"
    "NPM_HTTP_PORT=$($ports.NPM_HTTP_PORT)"
    "NPM_HTTPS_PORT=$($ports.NPM_HTTPS_PORT)"
  )
  $utf8 = New-Object System.Text.UTF8Encoding($false)
  [System.IO.File]::WriteAllText((Join-Path (Get-Location) '.env'), ($lines -join "`n") + "`n", $utf8)
  Ok "Wrote $((Join-Path (Get-Location) '.env'))"
}

# --- 7. launch --------------------------------------------------------------
Write-Host ''
Info "Starting the $mode stack..."
$upArgs = $composeFiles + @('up', '-d')
if ($build) { $upArgs += '--build' }
Invoke-Compose $upArgs
if ($LASTEXITCODE -ne 0) { Die 'docker compose failed to start the stack (see output above).' }

# --- 8. summary -------------------------------------------------------------
Write-Host ''
Ok 'Metriquee is starting. Endpoints:'
Write-Host ("   {0,-22} {1}" -f 'Dashboard',        "http://${publicHost}:$($ports.DASHBOARD_PORT)")
Write-Host ("   {0,-22} {1}" -f 'Collector ingest', "http://${publicHost}:$($ports.COLLECTOR_PORT)")
Write-Host ("   {0,-22} {1}" -f 'Query API',        "http://${publicHost}:$($ports.QUERY_API_PORT)")
Write-Host ("   {0,-22} {1}" -f 'RabbitMQ UI',      "http://${publicHost}:$($ports.RABBITMQ_MGMT_PORT) ($($cfg.RABBITMQ_USER))")
Write-Host ("   {0,-22} {1}" -f 'MinIO console',    "http://${publicHost}:$($ports.MINIO_CONSOLE_PORT) ($($cfg.MINIO_USER))")
if ($mode -eq 'development') {
  Write-Host ("   {0,-22} {1}" -f 'nginx proxy',   "http://${publicHost}:$($ports.INGEST_PORT) -> collector")
  Write-Host ("   {0,-22} {1}" -f 'Kibana',        "http://${publicHost}:$($ports.KIBANA_PORT) (elastic)")
  Write-Host ("   {0,-22} {1}" -f 'mongo-express', "http://${publicHost}:$($ports.MONGO_EXPRESS_PORT) ($($cfg.MONGO_EXPRESS_USER))")
  Write-Host ("   {0,-22} {1}" -f 'Proxy Manager', "http://${publicHost}:$($ports.NPM_ADMIN_PORT) (admin@example.com / changeme)")
}
Write-Host ''
Info "Open the dashboard, create an operator account, then 'Register app' to get a connection string."
$downArgs = ($composeFiles -join ' ')
Info "Stop with:  docker compose $downArgs down"
