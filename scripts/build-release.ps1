param(
    [string]$Version = "v1.0.0"
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $RepoRoot

$PyInstaller = Join-Path $RepoRoot ".venv\Scripts\pyinstaller.exe"
if (-not (Test-Path $PyInstaller)) {
    throw "PyInstaller not found. Run: .\.venv\Scripts\pip.exe install pyinstaller"
}

$DistRoot = Join-Path $RepoRoot "dist"
$BuildRoot = Join-Path $RepoRoot "build"
$AppDir = Join-Path $DistRoot "DesktopCalendarGlass"
$ZipPath = Join-Path $DistRoot "DesktopCalendarGlass-Windows.zip"

if (Test-Path $AppDir) { Remove-Item -Recurse -Force $AppDir }
if (Test-Path $ZipPath) { Remove-Item -Force $ZipPath }

Write-Host "[1/3] Building DesktopCalendarGlass.exe with PyInstaller..."
& $PyInstaller `
    --noconfirm `
    --clean `
    --onedir `
    --windowed `
    --name "DesktopCalendarGlass" `
    --icon "docs/icon.ico" `
    --add-data "wallpaper;wallpaper" `
    --add-data "backend/templates;backend/templates" `
    --hidden-import "backend.app.main" `
    --hidden-import "backend.app.config" `
    --hidden-import "backend.app.routers.appearance" `
    --hidden-import "backend.app.routers.auth" `
    --hidden-import "backend.app.routers.calendar" `
    --hidden-import "backend.app.routers.health" `
    --hidden-import "uvicorn.logging" `
    --hidden-import "uvicorn.loops.auto" `
    --hidden-import "uvicorn.protocols.http.auto" `
    --hidden-import "uvicorn.protocols.websockets.auto" `
    --hidden-import "uvicorn.lifespan.on" `
    --hidden-import "googleapiclient.discovery" `
    --hidden-import "google_auth_oauthlib.flow" `
    --hidden-import "webview.platforms.edgechromium" `
    --hidden-import "webview.platforms.winforms" `
    --hidden-import "pystray._win32" `
    --collect-all "tzdata" `
    --collect-all "webview" `
    --collect-all "pythonnet" `
    --collect-all "clr_loader" `
    --collect-data "googleapiclient" `
    "widget/run_widget.py"

if ($LASTEXITCODE -ne 0) {
    throw "PyInstaller build failed with exit code $LASTEXITCODE"
}

Write-Host "[2/3] Adding quick-start guide and empty data directory..."
New-Item -ItemType Directory -Force -Path (Join-Path $AppDir "data") | Out-Null
Copy-Item (Join-Path $RepoRoot "docs\GOOGLE_OAUTH_SETUP.md") (Join-Path $AppDir "GOOGLE_OAUTH_SETUP.md") -Force

$QuickStart = @"
Desktop Calendar Glass ($Version) - Quick Start
================================================

1. Double-click DesktopCalendarGlass.exe to launch the transparent desktop calendar widget.
2. Click the bottom-right gear button (or right-click the system tray icon) to adjust:
   - Language: Auto / Korean / English
   - Text Size: Overall UI (75%-150%), Event Title & Time (75%-150%), Auto-scale
   - Glass opacity, sheen, text tone, and window move/resize
3. To sync your Google Calendar:
   - Place your Google OAuth Desktop App JSON at: data\client_secret.json
     (See GOOGLE_OAUTH_SETUP.md for 2-minute setup instructions.)
   - Open http://127.0.0.1:18420/setup in your browser and connect one or more Google accounts.

Website: https://evev2345-cpu.github.io/google-calendar-widget/
GitHub:  https://github.com/evev2345-cpu/google-calendar-widget
"@
Set-Content -Path (Join-Path $AppDir "README_START.txt") -Value $QuickStart -Encoding UTF8

Write-Host "[3/3] Creating release archive $ZipPath..."
Compress-Archive -Path (Join-Path $AppDir "*") -DestinationPath $ZipPath -Force

$SizeMB = [Math]::Round((Get-Item $ZipPath).Length / 1MB, 1)
Write-Host "DONE: $ZipPath ($SizeMB MB)"
