# Build self-contained single-file Desktop Calendar Glass v2.0 (Windows x64)
$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Csproj = Join-Path $RepoRoot "native-wpf\DesktopCalendarGlass.csproj"
$PubDir = Join-Path $RepoRoot "dist\DesktopCalendarGlass-v2.0.0"
$ZipPath = Join-Path $RepoRoot "dist\DesktopCalendarGlass-Windows.zip"

$Dotnet = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if (-not $Dotnet) {
    $LocalDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
    if (Test-Path $LocalDotnet) { $Dotnet = $LocalDotnet }
}
if (-not $Dotnet) { throw "dotnet SDK 8.0+ not found." }

Remove-Item $PubDir -Recurse -Force -ErrorAction SilentlyContinue
& $Dotnet publish $Csproj `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $PubDir

Copy-Item (Join-Path $RepoRoot "docs\icon.ico") (Join-Path $PubDir "icon.ico") -Force

Remove-Item $ZipPath -Force -ErrorAction SilentlyContinue
Compress-Archive -Path "$PubDir\*" -DestinationPath $ZipPath -CompressionLevel Optimal
Write-Host "Release package created: $ZipPath"
