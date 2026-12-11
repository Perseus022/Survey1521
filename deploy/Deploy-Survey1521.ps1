<#
  Continuous deployment of Survey1521 to the local IIS site, pull-based (nothing reaches into this PC).

  Every run (the scheduled task runs it every few minutes):
    1. Fetches the branch from GitHub into a separate deploy clone (your working copy is not touched).
    2. Stops if that commit is already deployed, or if its GitHub CI check has not passed yet.
    3. Publishes a Release build to a staging folder.
    4. Takes the site offline for a few seconds (app_offline.htm), keeps a copy of the current files,
       copies the new build over them (App_Data, logs and appsettings.Production.json are kept),
       brings the site back and checks that /Login answers.
    5. If the check fails, puts the previous files back.

  Needs no administrator rights: the site folder gives Authenticated Users Modify.
  Log: %LOCALAPPDATA%\Survey1521-deploy\deploy.log

  Manual run:
    powershell -NoProfile -ExecutionPolicy Bypass -File .\Deploy-Survey1521.ps1            # deploy if there is a new commit
    powershell -NoProfile -ExecutionPolicy Bypass -File .\Deploy-Survey1521.ps1 -Force     # redeploy the current commit
#>
param(
    [string]$Repo      = 'https://github.com/Perseus022/Survey1521.git',
    [string]$Branch    = 'main',
    [string]$SiteDir   = 'C:\Sites\Survey1521',
    [string]$SiteUrl   = 'http://localhost:8081/Login',
    [string]$WorkDir   = (Join-Path $env:LOCALAPPDATA 'Survey1521-deploy'),
    [int]$KeepBackups  = 5,
    [switch]$SkipCiCheck,   # deploy without waiting for the GitHub CI result
    [switch]$Force          # deploy even if this commit is already deployed
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $WorkDir | Out-Null
$logFile  = Join-Path $WorkDir 'deploy.log'
$stateFile = Join-Path $WorkDir 'deployed.txt'   # last deployed commit
$failFile  = Join-Path $WorkDir 'failed.txt'     # last commit that failed, so it is not retried every few minutes
function Log($msg) { $line = "{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $msg; Add-Content -Path $logFile -Value $line -Encoding UTF8; Write-Host $line }

# Only one run at a time.
$mutex = New-Object System.Threading.Mutex($false, 'Global\Survey1521-deploy')
if (-not $mutex.WaitOne(0)) { Write-Host 'Another deploy is running.'; exit 0 }

try {
    # ---------- 1. Fetch ----------
    $src = Join-Path $WorkDir 'src'
    if (-not (Test-Path (Join-Path $src '.git'))) {
        Log "Cloning $Repo"
        & git clone --quiet --branch $Branch $Repo $src
        if ($LASTEXITCODE -ne 0) { throw 'git clone failed.' }
    }
    & git -C $src fetch --quiet origin $Branch
    if ($LASTEXITCODE -ne 0) { throw 'git fetch failed (no network?).' }
    $sha = (& git -C $src rev-parse "origin/$Branch").Trim()
    $short = $sha.Substring(0, 7)

    $deployed = if (Test-Path $stateFile) { (Get-Content $stateFile -Raw).Trim() } else { '' }
    if ($sha -eq $deployed -and -not $Force) { exit 0 }
    $failed = if (Test-Path $failFile) { (Get-Content $failFile -Raw).Trim() } else { '' }
    if ($sha -eq $failed -and -not $Force) { exit 0 }

    # ---------- 2. CI result on GitHub ----------
    if (-not $SkipCiCheck) {
        $api = ($Repo -replace '^https://github.com/', 'https://api.github.com/repos/' -replace '\.git$', '') + "/commits/$sha/check-runs"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $runs = (Invoke-RestMethod $api -Headers @{ 'User-Agent' = 'survey1521-deploy'; Accept = 'application/vnd.github+json' } -TimeoutSec 30).check_runs
        if (-not $runs) { Write-Host "$short has no CI result yet."; exit 0 }
        if ($runs | Where-Object status -ne 'completed') { Write-Host "$short CI still running."; exit 0 }
        $bad = $runs | Where-Object { $_.conclusion -notin 'success', 'skipped', 'neutral' }
        if ($bad) {
            Log "NOT DEPLOYED $short - CI failed: $(($bad | ForEach-Object { "$($_.name)=$($_.conclusion)" }) -join ', ')"
            Set-Content $failFile $sha; exit 1
        }
    }

    & git -C $src reset --quiet --hard $sha
    & git -C $src clean --quiet -fdx
    $subject = (& git -C $src log -1 --format=%s $sha)
    Log "Deploying $short  $subject"

    # ---------- 3. Build ----------
    $dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
    if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
    $env:DOTNET_ROOT = Split-Path $dotnet
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $out = Join-Path $WorkDir 'out'
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    $ErrorActionPreference = 'Continue'   # Windows PowerShell turns redirected stderr lines into errors
    $buildLog = & $dotnet publish (Join-Path $src 'Survey1521.csproj') -c Release -o $out 2>&1
    $buildExit = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($buildExit -ne 0) {
        Log "NOT DEPLOYED $short - build failed:"; $buildLog | Select-String 'error' | Select-Object -First 10 | ForEach-Object { Log "  $_" }
        Set-Content $failFile $sha; exit 1
    }

    # ---------- 4. Swap ----------
    $backupRoot = Join-Path $WorkDir 'backup'
    $backup = Join-Path $backupRoot ("{0:yyyyMMdd_HHmmss}_{1}" -f (Get-Date), $(if ($deployed) { $deployed.Substring(0, 7) } else { 'initial' }))
    $keep = @('App_Data', 'logs')                       # folders the site writes to
    $keepFiles = @('app_offline.htm', 'appsettings.Production.json')  # site-only files

    $offline = Join-Path $SiteDir 'app_offline.htm'
    Set-Content $offline -Encoding UTF8 -Value '<!DOCTYPE html><html lang="el"><meta charset="utf-8"><meta http-equiv="refresh" content="5"><title>Ενημέρωση</title><body style="font-family:Segoe UI,Arial;padding:3rem"><h1>Η εφαρμογή ενημερώνεται</h1><p>Θα είναι ξανά διαθέσιμη σε λίγα δευτερόλεπτα. Η σελίδα ανανεώνεται μόνη της.</p></body></html>'
    Start-Sleep -Seconds 3   # the ASP.NET Core Module stops the app and releases its files

    function Copy-Tree($from, $to) {
        # /MIR mirrors; site-only folders and files are excluded so they are neither copied nor deleted.
        & robocopy $from $to /MIR /R:5 /W:2 /NFL /NDL /NJH /NJS /NP /XD @($keep | ForEach-Object { Join-Path $to $_ }) @($keep | ForEach-Object { Join-Path $from $_ }) /XF @keepFiles | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy $from -> $to failed ($LASTEXITCODE)." }
    }

    try {
        Copy-Tree $SiteDir $backup
        Copy-Tree $out $SiteDir
    }
    catch {
        Log "Copy failed: $($_.Exception.Message). Restoring the previous files."
        if (Test-Path $backup) { Copy-Tree $backup $SiteDir }
        Remove-Item $offline -Force -ErrorAction SilentlyContinue
        Set-Content $failFile $sha; exit 1
    }
    Remove-Item $offline -Force

    # ---------- 5. Smoke test ----------
    $ok = $false
    for ($i = 0; $i -lt 12 -and -not $ok; $i++) {
        try { $ok = (Invoke-WebRequest $SiteUrl -UseBasicParsing -TimeoutSec 30).StatusCode -eq 200 } catch { Start-Sleep -Seconds 5 }
    }
    if (-not $ok) {
        Log "Site did not answer at $SiteUrl after deploying $short. Restoring the previous files."
        Set-Content $offline -Encoding UTF8 -Value 'Restoring'; Start-Sleep -Seconds 3
        Copy-Tree $backup $SiteDir
        Remove-Item $offline -Force
        Set-Content $failFile $sha; exit 1
    }

    Set-Content $stateFile $sha
    Remove-Item $failFile -ErrorAction SilentlyContinue
    Get-ChildItem $backupRoot -Directory | Sort-Object Name -Descending | Select-Object -Skip $KeepBackups | Remove-Item -Recurse -Force
    Log "DEPLOYED $short - $SiteUrl answers 200."
}
catch {
    Log "ERROR: $($_.Exception.Message)"
    exit 1
}
finally {
    $mutex.ReleaseMutex()
}
