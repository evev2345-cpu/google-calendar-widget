# Register Desktop Calendar Glass (Native WPF) to auto-start at Windows logon
$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$ExePath = Join-Path $RepoRoot "native-wpf\bin\Release\net8.0-windows\DesktopCalendarGlass.exe"
if (-not (Test-Path $ExePath)) {
    throw "DesktopCalendarGlass.exe not found at $ExePath. Run 'dotnet build native-wpf\DesktopCalendarGlass.csproj -c Release' first."
}

$TaskName = "DesktopCalendarGlassWidget"
$Action = New-ScheduledTaskAction -Execute $ExePath -WorkingDirectory (Split-Path -Parent $ExePath)
$Trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$Settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Seconds 0)

Register-ScheduledTask -TaskName $TaskName -Action $Action -Trigger $Trigger -Settings $Settings -Force | Out-Null
Write-Host "Registered Windows logon auto-start task: $TaskName -> $ExePath"
