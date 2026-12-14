# =============================================================================
# Metriquee installer (Windows / PowerShell)
#
# One-liner (PowerShell; newest release, or download/v1.2.3 for a given one):
#   irm https://github.com/metriquee/metriquee-self-hosted/releases/latest/download/install.ps1 | iex
#
# Or download and run:
#   ./install.ps1
#
# Metriquee runs from prebuilt multi-arch images on GHCR, so this script never
# compiles anything: it checks Docker, downloads the compose files for a pinned
# release, asks a few questions (production vs development, credentials, ports),
# writes a .env, pulls the images, and starts the stack. No git, no .NET SDK,
# no Node.
#
# Environment overrides:
#   $env:METRIQUEE_VERSION   release to install (e.g. 1.4.2). Default: the release this
#                            script is attached to; from the repository, the newest release.
#   $env:METRIQUEE_DIR       install directory. Default: ./metriquee
#   $env:METRIQUEE_BUILD=1   build the images from source instead of pulling them.
#                            Requires a full source checkout; run from infrastructure/.
# =============================================================================
$ErrorActionPreference = 'Stop'

$RepoSlug = 'metriquee/metriquee-self-hosted'
$RawBase  = "https://raw.githubusercontent.com/$RepoSlug"
$ApiBase  = "https://api.github.com/repos/$RepoSlug"

# The release workflow writes the version into the copy attached to each GitHub
# Release, so that installer always installs the images of its own release.
$ReleaseVersion = ''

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
function New-Pass([int]$Size = 16) {
  $bytes = New-Object 'System.Byte[]' $Size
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

# --- 2. pick the release ----------------------------------------------------
# A pinned version is the whole point: it makes the install reproducible, makes
# support answerable ("which version?"), and makes rollback a one-line edit.
$version = if ($env:METRIQUEE_VERSION) { $env:METRIQUEE_VERSION } else { $ReleaseVersion }
if ([string]::IsNullOrWhiteSpace($version)) {
  Info 'Looking up the newest release...'
  try {
    $rel = Invoke-RestMethod -Uri "$ApiBase/releases/latest" -Headers @{ 'User-Agent' = 'metriquee-installer' }
    $version = $rel.tag_name
  }
  catch {
    Die 'Could not reach the GitHub API to find the newest release. Set $env:METRIQUEE_VERSION="x.y.z" and re-run.'
  }
}
$version = $version -replace '^v', ''
$ref = "v$version"
Ok "Installing Metriquee $version"

# --- 3. locate or download the compose files --------------------------------
$projectDir = $null
if ((Test-Path 'docker-compose.yml') -and (Select-String -Path 'docker-compose.yml' -Pattern 'metriquee-platform' -Quiet)) {
  $projectDir = (Get-Location).Path
  Ok "Found Metriquee compose files in $projectDir - using them as-is."
}
else {
  $target = if ($env:METRIQUEE_DIR) { $env:METRIQUEE_DIR } else { 'metriquee' }
  Info "Downloading compose files into $target/ ..."
  New-Item -ItemType Directory -Force -Path $target | Out-Null
  foreach ($f in @('docker-compose.yml', 'docker-compose.dev.yml', 'docker-compose.build.yml', '.env.example', 'backup.ps1', 'restore.ps1')) {
    $dest = Join-Path $target ($f -replace '/', '\')
    try {
      Invoke-WebRequest -Uri "$RawBase/$ref/infrastructure/$f" -OutFile $dest -UseBasicParsing
    }
    catch {
      Die "Failed to download $f from $ref. Check the version and your network."
    }
  }
  $projectDir = (Resolve-Path $target).Path
  Ok "Downloaded into $target/."
}
Set-Location $projectDir

# --- 4. mode ----------------------------------------------------------------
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

# Opt-in source build. Only possible from a full checkout, because the dashboard
# image builds from a sibling ../front directory.
$buildFromSource = $false
if ($env:METRIQUEE_BUILD -eq '1') {
  if ((Test-Path 'docker-compose.build.yml') -and (Test-Path 'Metriquee.IngestApi/Dockerfile') -and (Test-Path '../front/Dockerfile')) {
    $composeFiles += @('-f', 'docker-compose.build.yml')
    $buildFromSource = $true
    Warn 'METRIQUEE_BUILD=1 - building images from source instead of pulling.'
  }
  else {
    Die 'METRIQUEE_BUILD=1 needs a full source checkout (run from infrastructure/ with a sibling front/).'
  }
}
Ok "Mode: $mode"

# --- 4b. resource profile -----------------------------------------------------
# Memory limits sized to what Docker can use: small (about 4 GB), medium (8 GB),
# large (16 GB or more). $env:METRIQUEE_PROFILE = small|medium|large overrides the guess.
$dockerMem = 0
try { $dockerMem = [int64](& docker info --format '{{.MemTotal}}' 2>$null) } catch { $dockerMem = 0 }
$dockerMemGb = [math]::Floor($dockerMem / 1GB)
if ($env:METRIQUEE_PROFILE) { $profileName = $env:METRIQUEE_PROFILE }
elseif ($dockerMemGb -ge 14) { $profileName = 'large' }
elseif ($dockerMemGb -ge 7 -or $dockerMemGb -eq 0) { $profileName = 'medium' }
else { $profileName = 'small' }
$profiles = @{
  small  = [ordered]@{ ES_HEAP = '512m'; ES_MEM_LIMIT = '1280m'; MONGO_CACHE_GB = '0.25'; MONGO_MEM_LIMIT = '768m'
                       RABBITMQ_MEM_LIMIT = '384m'; RABBITMQ_WATERMARK = '200MiB'
                       INGEST_MEM_LIMIT = '256m'; WORKER_MEM_LIMIT = '384m'; QUERY_MEM_LIMIT = '384m'; DASHBOARD_MEM_LIMIT = '64m' }
  medium = [ordered]@{ ES_HEAP = '1g'; ES_MEM_LIMIT = '2g'; MONGO_CACHE_GB = '1'; MONGO_MEM_LIMIT = '2g'
                       RABBITMQ_MEM_LIMIT = '512m'; RABBITMQ_WATERMARK = '300MiB'
                       INGEST_MEM_LIMIT = '384m'; WORKER_MEM_LIMIT = '768m'; QUERY_MEM_LIMIT = '768m'; DASHBOARD_MEM_LIMIT = '64m' }
  large  = [ordered]@{ ES_HEAP = '3g'; ES_MEM_LIMIT = '5g'; MONGO_CACHE_GB = '2.5'; MONGO_MEM_LIMIT = '4g'
                       RABBITMQ_MEM_LIMIT = '1g'; RABBITMQ_WATERMARK = '600MiB'
                       INGEST_MEM_LIMIT = '512m'; WORKER_MEM_LIMIT = '1g'; QUERY_MEM_LIMIT = '1g'; DASHBOARD_MEM_LIMIT = '128m' }
}
if (-not $profiles.ContainsKey($profileName)) { Die 'METRIQUEE_PROFILE must be small, medium or large.' }
$resources = $profiles[$profileName]
Ok "Resource profile: $profileName (Docker can use $dockerMemGb GB)"

# --- 5. credentials ---------------------------------------------------------
Write-Host ''
# There are no default passwords: each one is generated, and in manual mode the
# generated value is what pressing Enter keeps.
$credChoice = Read-Choice 'How should credentials be set?' 1 @(
  'Generate strong random passwords',
  'Enter them manually (Enter keeps a generated password)')

$cfg = [ordered]@{
  MONGO_USER = 'root'
  RABBITMQ_USER = 'admin'
  MONGO_EXPRESS_USER = 'admin'
}
foreach ($k in @('MONGO_PASSWORD', 'RABBITMQ_PASSWORD', 'ELASTIC_PASSWORD', 'ES_WRITER_PASSWORD', 'ES_READER_PASSWORD', 'KIBANA_PASSWORD', 'MONGO_EXPRESS_PASSWORD')) {
  $cfg[$k] = New-Pass
}
# Encrypts stored alert secrets; never asked for, always generated.
$cfg.SECRETS_ENCRYPTION_KEY = New-Pass 32

switch ($credChoice) {
  2 {
    $cfg.MONGO_USER       = Read-Default 'MongoDB username' $cfg.MONGO_USER
    $cfg.MONGO_PASSWORD   = Read-Default 'MongoDB password (URL-safe: letters/digits)' $cfg.MONGO_PASSWORD
    $cfg.RABBITMQ_USER    = Read-Default 'RabbitMQ username' $cfg.RABBITMQ_USER
    $cfg.RABBITMQ_PASSWORD = Read-Default 'RabbitMQ password' $cfg.RABBITMQ_PASSWORD
    $cfg.ELASTIC_PASSWORD = Read-Default "Elasticsearch 'elastic' password" $cfg.ELASTIC_PASSWORD
    $cfg.ES_WRITER_PASSWORD = Read-Default 'Elasticsearch metriquee_writer password' $cfg.ES_WRITER_PASSWORD
    $cfg.ES_READER_PASSWORD = Read-Default 'Elasticsearch metriquee_reader password' $cfg.ES_READER_PASSWORD
  }
  default { Ok 'Generated strong random passwords.' }
}

# --- 6. host + ports --------------------------------------------------------
Write-Host ''
$publicHost = Read-Default 'Public hostname/IP the browser will use to reach this server' 'localhost'

$ports = [ordered]@{
  METRIQUEE_PORT = 8380; INGEST_API_PORT = 5000; QUERY_API_PORT = 5001
  ELASTIC_HTTP_PORT = 9200; ELASTIC_TRANSPORT_PORT = 9300
  RABBITMQ_AMQP_PORT = 5672; RABBITMQ_MGMT_PORT = 15672; MONGO_PORT = 27017
  KIBANA_PORT = 5601; MONGO_EXPRESS_PORT = 8081; NPM_ADMIN_PORT = 81; NPM_HTTP_PORT = 8090; NPM_HTTPS_PORT = 443
}
$custom = Read-Default 'Customize host ports? (y/N)' 'N'
if ($custom -match '^[Yy]') {
  $ports.METRIQUEE_PORT = [int](Read-Default 'Metriquee port (dashboard, /api and /ingest)' $ports.METRIQUEE_PORT)
}

# $publicHost is only used for the summary below. No URL settings go into .env:
# one port serves the dashboard, the Query API (/api) and ingest (/ingest), and
# the Query API derives the ingest URL from the address the operator opened, so
# it is right from wherever you open it.

# --- 7. write .env ----------------------------------------------------------
$writeEnv = $true
if (Test-Path '.env') {
  $ovr = Read-Default '.env already exists - overwrite? (y/N)' 'N'
  if ($ovr -notmatch '^[Yy]') { $writeEnv = $false; Warn 'Keeping existing .env.' }
}
if ($writeEnv) {
  $lines = @(
    "# Generated by install.ps1 on $(Get-Date)"
    ""
    "# Release to run. Upgrade by changing this line, then:"
    "#   docker compose pull; docker compose up -d"
    "METRIQUEE_VERSION=$version"
    ""
    "MONGO_USER=$($cfg.MONGO_USER)"
    "MONGO_PASSWORD=$($cfg.MONGO_PASSWORD)"
    "RABBITMQ_USER=$($cfg.RABBITMQ_USER)"
    "RABBITMQ_PASSWORD=$($cfg.RABBITMQ_PASSWORD)"
    "ELASTIC_PASSWORD=$($cfg.ELASTIC_PASSWORD)"
    "ES_WRITER_PASSWORD=$($cfg.ES_WRITER_PASSWORD)"
    "ES_READER_PASSWORD=$($cfg.ES_READER_PASSWORD)"
    "# Encrypts stored alert secrets. Back it up with the data: without it they cannot be read."
    "SECRETS_ENCRYPTION_KEY=$($cfg.SECRETS_ENCRYPTION_KEY)"
    ""
    "# Memory: the $profileName profile (see .env.example for the others). Change any value, then"
    "#   docker compose up -d"
    ($resources.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" })
    "# Batches one worker processes in parallel (0 = one per CPU core)."
    "WORKER_CONCURRENCY=0"
    ""
    '# The one published port: dashboard at /, Query API at /api, ingest at /ingest.'
    "METRIQUEE_PORT=$($ports.METRIQUEE_PORT)"
    ''
    '# Development overlay only (docker-compose.dev.yml)'
    "INGEST_API_PORT=$($ports.INGEST_API_PORT)"
    "QUERY_API_PORT=$($ports.QUERY_API_PORT)"
    "ELASTIC_HTTP_PORT=$($ports.ELASTIC_HTTP_PORT)"
    "ELASTIC_TRANSPORT_PORT=$($ports.ELASTIC_TRANSPORT_PORT)"
    "RABBITMQ_AMQP_PORT=$($ports.RABBITMQ_AMQP_PORT)"
    "RABBITMQ_MGMT_PORT=$($ports.RABBITMQ_MGMT_PORT)"
    "MONGO_PORT=$($ports.MONGO_PORT)"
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
else {
  # An existing .env may predate version pinning, or pin an older release than
  # the one being installed. Either way the stack would come up on the wrong
  # images without a word, so say so rather than fixing it behind their back.
  $existing = (Select-String -Path '.env' -Pattern '^METRIQUEE_VERSION=(.*)$' | Select-Object -First 1)
  if ($null -eq $existing) {
    Warn "Existing .env has no METRIQUEE_VERSION; add 'METRIQUEE_VERSION=$version' to run this release."
  }
  elseif ($existing.Matches[0].Groups[1].Value.Trim() -ne $version) {
    $pinned = $existing.Matches[0].Groups[1].Value.Trim()
    Warn "Existing .env pins METRIQUEE_VERSION=$pinned; that is what will run, not $version."
  }
}

# --- 8. launch --------------------------------------------------------------
Write-Host ''
if ($buildFromSource) {
  Info "Building the $mode stack from source (this takes a few minutes)..."
  Invoke-Compose ($composeFiles + @('up', '-d', '--build'))
  if ($LASTEXITCODE -ne 0) { Die 'docker compose failed to build/start the stack (see output above).' }
}
else {
  Info 'Pulling images...'
  Invoke-Compose ($composeFiles + @('pull'))
  if ($LASTEXITCODE -ne 0) { Die 'docker compose failed to pull the images (see output above).' }
  Info "Starting the $mode stack..."
  Invoke-Compose ($composeFiles + @('up', '-d'))
  if ($LASTEXITCODE -ne 0) { Die 'docker compose failed to start the stack (see output above).' }
}

# --- 9. summary -------------------------------------------------------------
Write-Host ''
Ok "Metriquee $version is starting. Endpoints:"
Write-Host ("   {0,-22} {1}" -f 'Dashboard',        "http://${publicHost}:$($ports.METRIQUEE_PORT)")
Write-Host ("   {0,-22} {1}" -f 'Ingest',           "http://${publicHost}:$($ports.METRIQUEE_PORT)/ingest")
if ($mode -eq 'development') {
  Write-Host ("   {0,-22} {1}" -f 'Ingest API',    "http://${publicHost}:$($ports.INGEST_API_PORT) (direct)")
  Write-Host ("   {0,-22} {1}" -f 'Query API',     "http://${publicHost}:$($ports.QUERY_API_PORT) (direct)")
  Write-Host ("   {0,-22} {1}" -f 'RabbitMQ UI',   "http://${publicHost}:$($ports.RABBITMQ_MGMT_PORT) ($($cfg.RABBITMQ_USER))")
  Write-Host ("   {0,-22} {1}" -f 'Kibana',        "http://${publicHost}:$($ports.KIBANA_PORT) (elastic)")
  Write-Host ("   {0,-22} {1}" -f 'mongo-express', "http://${publicHost}:$($ports.MONGO_EXPRESS_PORT) ($($cfg.MONGO_EXPRESS_USER))")
  Write-Host ("   {0,-22} {1}" -f 'Proxy Manager', "http://${publicHost}:$($ports.NPM_ADMIN_PORT) (admin@example.com / changeme)")
}
Write-Host ''
Info "Open the dashboard, create an operator account, then 'Register app' to get a connection string."
Info "Installed in: $((Get-Location).Path)"
$composeArgsText = ($composeFiles -join ' ')
Info "Upgrade:  edit METRIQUEE_VERSION in .env, then  docker compose $composeArgsText pull; docker compose $composeArgsText up -d"
Info "Stop:     docker compose $composeArgsText down"
Info "Backup:   .\backup.ps1  (restore: .\restore.ps1 .\backups\<archive>; nightly task in instructions/05-deployment.md)"

# Plain HTTP: session cookies and ingest keys cross the network unencrypted.
if ($publicHost -notin @('localhost', '127.0.0.1', '::1')) {
  Write-Host ''
  Warn "Metriquee is served over plain HTTP on port $($ports.METRIQUEE_PORT). Anyone on the network path can"
  Warn 'read sign-in sessions and ingest keys. For anything beyond a trusted LAN, put an HTTPS'
  Warn 'reverse proxy (Caddy, nginx, Traefik) in front: see instructions/05-deployment.md.'
}
