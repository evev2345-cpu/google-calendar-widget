<#
.SYNOPSIS
    Registers Desktop Calendar Glass transparent desktop widget as a Windows logon Scheduled Task.
#>
[CmdletBinding()]
param(
    [switch]$StartNow
)

$ErrorActionPreference = "Stop"

$TaskName = "DesktopCalendarGlassWidget"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$VbsPath = Join-Path $RepoRoot "scripts\run-widget-hidden.vbs"
$PythonwPath = Join-Path $RepoRoot ".venv\Scripts\pythonw.exe"

if (-not (Test-Path $VbsPath)) {
    throw "Missing widget launcher script: $VbsPath"
}
if (-not (Test-Path $PythonwPath)) {
    throw "Missing virtual environment pythonw.exe: $PythonwPath"
}

$CurrentUser = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name

$Action = New-ScheduledTaskAction `
    -Execute "wscript.exe" `
    -Argument "`"$VbsPath`"" `
    -WorkingDirectory $RepoRoot

$Trigger = New-ScheduledTaskTrigger -AtLogOn -User $CurrentUser

$Settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -StartWhenAvailable `
    -RestartCount 3 `
    -RestartInterval (New-TimeSpan -Minutes 1) `
    -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -MultipleInstances IgnoreNew

$Principal = New-ScheduledTaskPrincipal `
    -UserId $CurrentUser `
    -LogonType Interactive `
    -RunLevel Limited

Register-ScheduledTask `
    -TaskName $TaskName `
    -Action $Action `
    -Trigger $Trigger `
    -Settings $Settings `
    -Principal $Principal `
    -Description "Starts Desktop Calendar Glass transparent desktop widget at user logon." `
    -Force | Out-Null

Write-Host "[OK] Scheduled Task '$TaskName' registered for user '$CurrentUser'." -ForegroundColor Green

if ($StartNow) {
    Start-ScheduledTask -TaskName $TaskName
    Write-Host "[OK] Started Scheduled Task '$TaskName'." -ForegroundColor Green
}
