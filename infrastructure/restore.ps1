<#
=============================================================================
Metriquee restore (Windows PowerShell 5.1+ / PowerShell 7). Run from this
directory (next to .env):

  .\restore.ps1 .\backups\metriquee-20261213-023000.tar.gz

Restores an archive written by backup.ps1 or backup.sh, replacing what is there now:
  1. stops the Metriquee services (storage services keep running)
  2. MongoDB: the `logging` database is replaced by the dump
  3. Elasticsearch: the snapshot repository is replaced by the archived one
     and the log-events data stream is restored from its snapshot
  4. .env: if the archived one differs, asks before taking it over (the current
     one is kept as .env.before-restore). The storage passwords (MongoDB,
     RabbitMQ, Elasticsearch) stay as they are on this machine, because they
     live in this machine's volumes; everything else, SECRETS_ENCRYPTION_KEY
     above all (without it stored alert channel secrets cannot be read), comes
     from the backup
  5. starts the stack and waits until every service is healthy

Restore onto the same Metriquee version the backup was taken with (shown
before anything changes). Add -Yes to skip the questions (the .env is then
taken over too).
=============================================================================
#>
param(
  [Parameter(Mandatory = $true, Position = 0)][string]$Archive,
  [switch]$Yes
)
# 'Continue', not 'Stop': Windows PowerShell turns docker's progress output on stderr into a terminating
# error under 'Stop'. Every docker call checks its exit code instead, and file steps pass -ErrorAction Stop.
$ErrorActionPreference = 'Continue'

function Write-Step($msg) { Write-Host "==> $msg" }
function Stop-WithError($msg) { Write-Host "ERROR: $msg" -ForegroundColor Red; exit 1 }

if (-not (Test-Path -LiteralPath $Archive)) { Stop-WithError "No such file: $Archive" }
$Archive = (Resolve-Path -LiteralPath $Archive).Path
Set-Location -LiteralPath $PSScriptRoot
if (-not (Test-Path .env)) { Stop-WithError 'No .env here. Run this script from the directory that holds docker-compose.yml and .env.' }

function Confirm-Step($question) {
  if ($Yes) { return $true }
  $answer = Read-Host "$question [y/N]"
  return $answer -match '^(y|yes)$'
}
function Get-EnvValue($file, $key, $default) {
  $line = Get-Content $file | Where-Object { $_ -match "^$key=" } | Select-Object -Last 1
  if ($line) { $value = $line.Substring($key.Length + 1).Trim() } else { $value = '' }
  if ($value) { return $value } else { return $default }
}
function Invoke-Compose {
  & docker compose @args
  if ($LASTEXITCODE -ne 0) { Stop-WithError "docker compose $($args -join ' ') failed." }
}

$work = Join-Path ([IO.Path]::GetTempPath()) ("metriquee-restore-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -ErrorAction Stop | Out-Null
try {
  & tar.exe -C $work -xzf $Archive
  if ($LASTEXITCODE -ne 0) { Stop-WithError "Could not read $Archive." }
  foreach ($f in 'manifest', 'env', 'mongo.archive.gz', 'es-repo.tar') {
    if (-not (Test-Path (Join-Path $work $f))) { Stop-WithError "$Archive is not a Metriquee backup (no $f)." }
  }
  $snapshot = Get-EnvValue (Join-Path $work 'manifest') 'snapshot' ''
  Write-Step ("Backup: " + ((Get-Content (Join-Path $work 'manifest')) -join ' '))
  if (-not (Confirm-Step 'Replace ALL current Metriquee data with this backup?')) { Stop-WithError 'Cancelled; nothing was changed.' }

  # The archived .env decides the settings; ask now, before anything stops.
  $useEnv = $false
  if ((Get-FileHash (Join-Path $work 'env')).Hash -ne (Get-FileHash .env).Hash) {
    $useEnv = Confirm-Step 'The backup''s .env differs from the current one. Replace .env (the current one is kept as .env.before-restore)?'
  }

  $mongoUser = Get-EnvValue .env 'MONGO_USER' 'root'
  $mongoPassword = Get-EnvValue .env 'MONGO_PASSWORD' ''
  $elasticPassword = Get-EnvValue .env 'ELASTIC_PASSWORD' ''
  $repoPath = '/usr/share/elasticsearch/backup'

  # Arguments to docker carry no double quotes (Windows PowerShell mangles them); a body goes in on stdin.
  function Invoke-Es($method, $path, $body = '') {
    $curl = 'set -f; curl -fsS -u $ES_AUTH -X $1 http://localhost:9200/$2 -H Content-Type:application/json'
    if ($body) {
      $out = $body | & docker compose exec -T -e "ES_AUTH=elastic:$elasticPassword" elasticsearch sh -c "$curl --data-binary @-" sh $method $path
    } else {
      $out = & docker compose exec -T -e "ES_AUTH=elastic:$elasticPassword" elasticsearch sh -c $curl sh $method $path
    }
    return [pscustomobject]@{ Ok = ($LASTEXITCODE -eq 0); Body = ($out -join "`n") }
  }

  Write-Step 'Stopping the Metriquee services'
  & docker compose stop dashboard query-api ingest-api worker-service 2>&1 | Out-Null
  Invoke-Compose up -d --wait mongo elasticsearch

  # Files go into the containers with `docker compose cp`: PowerShell 5.1 pipes would corrupt binary input.
  Write-Step 'Restoring MongoDB'
  Invoke-Compose cp (Join-Path $work 'mongo.archive.gz') mongo:/tmp/mongo.archive.gz
  # Drop the database first: collections created after the backup must not survive the restore.
  Invoke-Compose exec -T -e "MONGO_PASSWORD=$mongoPassword" mongo `
    sh -c 'mongosh --quiet --username $1 --password $MONGO_PASSWORD --authenticationDatabase admin logging --eval db.dropDatabase\(\) > /dev/null && mongorestore --quiet --username $1 --password $MONGO_PASSWORD --authenticationDatabase admin --nsInclude logging.\* --archive=/tmp/mongo.archive.gz --gzip; status=$?; rm -f /tmp/mongo.archive.gz; exit $status' `
    sh $mongoUser

  Write-Step "Restoring Elasticsearch snapshot $snapshot"
  Invoke-Compose cp (Join-Path $work 'es-repo.tar') elasticsearch:/tmp/es-repo.tar
  Invoke-Compose exec -T -u 0 elasticsearch sh -c 'rm -rf $1/* && tar -C $1 -xf /tmp/es-repo.tar && chown -R 1000:0 $1 && rm -f /tmp/es-repo.tar' sh $repoPath
  Invoke-Es DELETE '_snapshot/metriquee' | Out-Null
  $registered = Invoke-Es PUT '_snapshot/metriquee' "{`"type`":`"fs`",`"settings`":{`"location`":`"$repoPath`"}}"
  if (-not $registered.Ok) { Stop-WithError "Registering the snapshot repository failed: $($registered.Body)" }
  Invoke-Es DELETE '_data_stream/log-events' | Out-Null
  $restored = Invoke-Es POST "_snapshot/metriquee/$snapshot/_restore?wait_for_completion=true" '{"indices":"log-events","include_global_state":false}'
  if (-not $restored.Ok -or $restored.Body -notmatch '"failed":0') { Stop-WithError "Elasticsearch restore failed: $($restored.Body)" }

  if ($useEnv) {
    # The backup's settings, with this machine's storage credentials.
    $keepKeys = '^(MONGO_USER|MONGO_PASSWORD|RABBITMQ_USER|RABBITMQ_PASSWORD|ELASTIC_PASSWORD|ES_WRITER_PASSWORD|ES_READER_PASSWORD|KIBANA_PASSWORD|MONGO_EXPRESS_USER|MONGO_EXPRESS_PASSWORD)='
    $merged = @(Get-Content (Join-Path $work 'env') | Where-Object { $_ -notmatch $keepKeys }) + @(Get-Content .env | Where-Object { $_ -match $keepKeys })
    Copy-Item .env .env.before-restore -Force -ErrorAction Stop
    [IO.File]::WriteAllText((Join-Path $PWD '.env'), (($merged -join "`n") + "`n"))
    Write-Step 'Took over the backup''s .env, keeping this machine''s storage passwords (previous one in .env.before-restore)'
  }

  Write-Step 'Starting Metriquee'
  & docker compose up -d --wait --wait-timeout 300
  if ($LASTEXITCODE -ne 0) { Stop-WithError 'Not every service became healthy; check: docker compose ps' }
  Write-Step 'Restore complete'
}
finally {
  Remove-Item -Recurse -Force -LiteralPath $work -ErrorAction SilentlyContinue
}
