<#
.SYNOPSIS
    Removes the Desktop Calendar Glass Widget Windows logon Scheduled Task.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$TaskName = "DesktopCalendarGlassWidget"

$Existing = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
if ($null -eq $Existing) {
    Write-Host "[INFO] Scheduled Task '$TaskName' is not installed." -ForegroundColor Yellow
    exit 0
}

try {
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
} catch {
}

Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
Write-Host "[OK] Scheduled Task '$TaskName' removed." -ForegroundColor Green
