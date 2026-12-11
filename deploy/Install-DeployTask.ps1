<#
  Registers the scheduled task "Survey1521 deploy" for the current Windows user.
  It runs Deploy-Survey1521.ps1 every 5 minutes while this user is signed in. No administrator rights needed.
  The task runs the copy of the scripts in %LOCALAPPDATA%\Survey1521-deploy\bin, so it does not depend on this folder.

    powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-DeployTask.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-DeployTask.ps1 -Remove
#>
param([int]$EveryMinutes = 5, [switch]$Remove)
$ErrorActionPreference = 'Stop'
$name = 'Survey1521 deploy'
if ($Remove) { Unregister-ScheduledTask -TaskName $name -Confirm:$false; "Removed '$name'."; return }

$bin = Join-Path $env:LOCALAPPDATA 'Survey1521-deploy\bin'
New-Item -ItemType Directory -Force $bin | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'Deploy-Survey1521.ps1'), (Join-Path $PSScriptRoot 'run-hidden.vbs') $bin -Force

$action    = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument ('"{0}"' -f (Join-Path $bin 'run-hidden.vbs'))
$trigger   = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes $EveryMinutes)
$settings  = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 20) -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
$principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null
"Registered '$name': every $EveryMinutes minutes while $env:USERNAME is signed in. Log: $(Join-Path $env:LOCALAPPDATA 'Survey1521-deploy\deploy.log')"
