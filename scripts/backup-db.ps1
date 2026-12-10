<#
  Backs up the Survey1521 database and copies the file to separate storage.
  Run every 15 minutes during calling hours from Windows Task Scheduler (see README.md).
  SQL Server Express has no SQL Server Agent, so this script takes its place.

  Example:
    powershell -NoProfile -ExecutionPolicy Bypass -File C:\Survey1521\scripts\backup-db.ps1 `
      -Instance ".\SQLEXPRESS" -Database Survey1521 -LocalDir "D:\SurveyBackup" -CopyTo "\\backupserver\survey1521" -KeepDays 14
#>
param(
    [string]$Instance = ".\SQLEXPRESS",
    [string]$Database = "Survey1521",
    [string]$LocalDir = "D:\SurveyBackup",   # must be writable by the SQL Server service account
    [string]$CopyTo = "",                    # network share or other disk; leave empty to skip
    [int]$KeepDays = 14
)

$ErrorActionPreference = "Stop"
$stamp = Get-Date -Format "yyyyMMdd_HHmm"
$file = Join-Path $LocalDir "$Database`_$stamp.bak"
$log = Join-Path $LocalDir "backup.log"

New-Item -ItemType Directory -Force -Path $LocalDir | Out-Null

try {
    # COPY_ONLY full backup with checksum; the database is small (<100 MB), so a full backup every 15 minutes is cheap.
    $sql = "BACKUP DATABASE [$Database] TO DISK = N'$file' WITH COPY_ONLY, CHECKSUM, COMPRESSION, INIT;"
    & sqlcmd -S $Instance -E -b -Q $sql | Out-Null
    if ($LASTEXITCODE -ne 0) {
        # SQL Server Express does not support COMPRESSION on some versions: retry without it.
        $sql = "BACKUP DATABASE [$Database] TO DISK = N'$file' WITH COPY_ONLY, CHECKSUM, INIT;"
        & sqlcmd -S $Instance -E -b -Q $sql | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "sqlcmd BACKUP failed with exit code $LASTEXITCODE" }
    }

    & sqlcmd -S $Instance -E -b -Q "RESTORE VERIFYONLY FROM DISK = N'$file' WITH CHECKSUM;" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "RESTORE VERIFYONLY failed for $file" }

    if ($CopyTo) {
        New-Item -ItemType Directory -Force -Path $CopyTo | Out-Null
        Copy-Item $file -Destination $CopyTo -Force
        Get-ChildItem $CopyTo -Filter "$Database`_*.bak" | Where-Object LastWriteTime -lt (Get-Date).AddDays(-$KeepDays) | Remove-Item -Force
    }
    Get-ChildItem $LocalDir -Filter "$Database`_*.bak" | Where-Object LastWriteTime -lt (Get-Date).AddDays(-$KeepDays) | Remove-Item -Force

    Add-Content $log "$(Get-Date -Format s) OK $file"
}
catch {
    Add-Content $log "$(Get-Date -Format s) FAILED $($_.Exception.Message)"
    exit 1
}
