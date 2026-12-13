<#
=============================================================================
Metriquee backup (Windows PowerShell 5.1+ / PowerShell 7). Run from this
directory (next to .env):

  .\backup.ps1

Writes BACKUP_DIR\metriquee-<UTC date-time>.tar.gz holding:
  mongo.archive.gz   mongodump of the `logging` database, taken while the stack
                     keeps running (gzip archive)
  es-repo.tar        the Elasticsearch snapshot repository, with a new snapshot
                     of the log-events data stream. Snapshots are incremental:
                     the repository (in its own volume) shares unchanged data
                     between snapshots, so each new one adds only what changed
  env                a copy of .env (holds SECRETS_ENCRYPTION_KEY, without
                     which stored alert channel secrets cannot be read)
  manifest           version, time and snapshot name

Only the newest BACKUP_KEEP archives (default 7) and Elasticsearch snapshots
are kept; older ones are deleted. The archive contains secrets: keep copies off
this machine, somewhere only you can read.

Settings (from .env or the environment):
  BACKUP_DIR   where archives go (default .\backups)
  BACKUP_KEEP  how many to keep (default 7)

Nightly with Task Scheduler (run once, as an administrator):
  schtasks /Create /TN "Metriquee backup" /SC DAILY /ST 02:30 /TR "powershell -NoProfile -ExecutionPolicy Bypass -File C:\metriquee\backup.ps1"
=============================================================================
#>
# 'Continue', not 'Stop': Windows PowerShell turns docker's progress output on stderr into a terminating
# error under 'Stop'. Every docker call checks its exit code instead, and file steps pass -ErrorAction Stop.
$ErrorActionPreference = 'Continue'
Set-Location -LiteralPath $PSScriptRoot

function Write-Step($msg) { Write-Host "==> $msg" }
function Stop-WithError($msg) { Write-Host "ERROR: $msg" -ForegroundColor Red; exit 1 }

if (-not (Test-Path .env)) { Stop-WithError 'No .env here. Run this script from the directory that holds docker-compose.yml and .env.' }
function Get-EnvValue($key, $default) {
  $fromEnvironment = [Environment]::GetEnvironmentVariable($key)
  if ($fromEnvironment) { return $fromEnvironment }
  $line = Get-Content .env | Where-Object { $_ -match "^$key=" } | Select-Object -Last 1
  if ($line) { $value = $line.Substring($key.Length + 1).Trim() } else { $value = '' }
  if ($value) { return $value } else { return $default }
}

function Invoke-Compose {
  & docker compose @args
  if ($LASTEXITCODE -ne 0) { Stop-WithError "docker compose $($args -join ' ') failed." }
}

$backupDir = Get-EnvValue 'BACKUP_DIR' '.\backups'
$keep = [int](Get-EnvValue 'BACKUP_KEEP' '7')
if ($keep -lt 1) { Stop-WithError 'BACKUP_KEEP must be at least 1.' }
$mongoUser = Get-EnvValue 'MONGO_USER' 'root'
$mongoPassword = Get-EnvValue 'MONGO_PASSWORD' ''
$elasticPassword = Get-EnvValue 'ELASTIC_PASSWORD' ''
$version = Get-EnvValue 'METRIQUEE_VERSION' 'latest'
if (-not $mongoPassword -or -not $elasticPassword) { Stop-WithError 'MONGO_PASSWORD and ELASTIC_PASSWORD must be set in .env.' }

$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$snapshot = "metriquee-$stamp"
$repoPath = '/usr/share/elasticsearch/backup'
New-Item -ItemType Directory -Force -Path $backupDir -ErrorAction Stop | Out-Null
$work = Join-Path ([IO.Path]::GetTempPath()) ("metriquee-backup-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -ErrorAction Stop | Out-Null

# Elasticsearch API through the container (no published port needed). Returns the response body.
# Arguments to docker carry no double quotes (Windows PowerShell mangles them); a body goes in on stdin.
function Invoke-Es($method, $path, $body = '') {
  $curl = 'set -f; curl -fsS -u $ES_AUTH -X $1 http://localhost:9200/$2 -H Content-Type:application/json'
  if ($body) {
    $out = $body | & docker compose exec -T -e "ES_AUTH=elastic:$elasticPassword" elasticsearch sh -c "$curl --data-binary @-" sh $method $path
  } else {
    $out = & docker compose exec -T -e "ES_AUTH=elastic:$elasticPassword" elasticsearch sh -c $curl sh $method $path
  }
  if ($LASTEXITCODE -ne 0) { Stop-WithError "Elasticsearch $method $path failed: $out" }
  return ($out -join "`n")
}

try {
  # Files are made inside the containers and copied out: PowerShell 5.1 pipes would corrupt binary output.
  Write-Step 'Dumping MongoDB (database logging)'
  Invoke-Compose exec -T -e "MONGO_PASSWORD=$mongoPassword" mongo `
    sh -c 'mongodump --quiet --username $1 --password $MONGO_PASSWORD --authenticationDatabase admin --db logging --archive=/tmp/mongo.archive.gz --gzip' `
    sh $mongoUser
  Invoke-Compose cp mongo:/tmp/mongo.archive.gz (Join-Path $work 'mongo.archive.gz')
  Invoke-Compose exec -T mongo rm -f /tmp/mongo.archive.gz

  Write-Step "Taking Elasticsearch snapshot $snapshot"
  # The repository volume is created root-owned; Elasticsearch runs as uid 1000.
  Invoke-Compose exec -T -u 0 elasticsearch chown 1000:0 $repoPath
  Invoke-Es PUT '_snapshot/metriquee' "{`"type`":`"fs`",`"settings`":{`"location`":`"$repoPath`"}}" | Out-Null
  $result = Invoke-Es PUT "_snapshot/metriquee/${snapshot}?wait_for_completion=true" '{"indices":"log-events","include_global_state":false,"ignore_unavailable":true}'
  if ($result -notmatch '"state":"SUCCESS"') { Stop-WithError "Elasticsearch snapshot did not succeed: $result" }
  Invoke-Compose exec -T elasticsearch tar -C $repoPath -cf /tmp/es-repo.tar .
  Invoke-Compose cp elasticsearch:/tmp/es-repo.tar (Join-Path $work 'es-repo.tar')
  Invoke-Compose exec -T elasticsearch rm -f /tmp/es-repo.tar

  Copy-Item .env (Join-Path $work 'env') -ErrorAction Stop
  $created = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
  [IO.File]::WriteAllText((Join-Path $work 'manifest'), "version=$version`ncreated=$created`nsnapshot=$snapshot`n")

  $archive = Join-Path (Resolve-Path $backupDir) "metriquee-$stamp.tar.gz"
  & tar.exe -C $work -czf $archive manifest env mongo.archive.gz es-repo.tar
  if ($LASTEXITCODE -ne 0) { Stop-WithError 'Writing the archive failed.' }
  Write-Step ("Wrote $archive ({0:N1} MB)" -f ((Get-Item $archive).Length / 1MB))

  # --- rotation ---------------------------------------------------------------
  Get-ChildItem -Path $backupDir -Filter 'metriquee-*.tar.gz' | Sort-Object Name -Descending | Select-Object -Skip $keep | ForEach-Object {
    Remove-Item -LiteralPath $_.FullName
    Write-Step "Deleted old backup $($_.Name)"
  }
  $all = Invoke-Es GET '_snapshot/metriquee/_all'
  [regex]::Matches($all, '"snapshot":"([^"]*)"') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Descending | Select-Object -Skip $keep | ForEach-Object {
    Invoke-Es DELETE "_snapshot/metriquee/$_" | Out-Null
    Write-Step "Deleted old Elasticsearch snapshot $_"
  }

  Write-Step 'Backup complete'
}
finally {
  Remove-Item -Recurse -Force -LiteralPath $work -ErrorAction SilentlyContinue
}
