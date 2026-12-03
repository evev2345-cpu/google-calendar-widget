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

Write-Host "[2/3] Adding quick-start guide and bundling desktop OAuth client..."
$DistDataDir = Join-Path $AppDir "data"
New-Item -ItemType Directory -Force -Path $DistDataDir | Out-Null

$LocalSecret = Join-Path $RepoRoot "data\client_secret.json"
if (Test-Path $LocalSecret) {
    Copy-Item $LocalSecret (Join-Path $DistDataDir "client_secret.json") -Force
}

$QuickStart = @"
Desktop Calendar Glass ($Version)
==================================

1. DesktopCalendarGlass.exe 를 실행하세요.
2. 위젯 우측 하단 설정(⚙) → 'Google 연결 설정' (또는 http://127.0.0.1:18420/setup)에서
   '+ Google 계정 추가'를 눌러 바로 로그인하면 일정이 동기화됩니다.
3. 설정(⚙)에서 언어(한국어/English), 텍스트 크기(75%~150%), 유리 투명도, 창 위치를
   실시간으로 조절할 수 있습니다.

---

1. Double-click DesktopCalendarGlass.exe to launch the widget.
2. Open Settings (⚙) → 'Google Account Setup' (or http://127.0.0.1:18420/setup) and
   click '+ Add Google Account' to sign in and sync your calendars.
3. Adjust language, text size (75%-150%), glass opacity, and window position in real time.

Website: https://evev2345-cpu.github.io/google-calendar-widget/
GitHub:  https://github.com/evev2345-cpu/google-calendar-widget
"@
Set-Content -Path (Join-Path $AppDir "README_START.txt") -Value $QuickStart -Encoding UTF8

Write-Host "[3/3] Creating release archive $ZipPath..."
Compress-Archive -Path (Join-Path $AppDir "*") -DestinationPath $ZipPath -Force

$SizeMB = [Math]::Round((Get-Item $ZipPath).Length / 1MB, 1)
Write-Host "DONE: $ZipPath ($SizeMB MB)"
