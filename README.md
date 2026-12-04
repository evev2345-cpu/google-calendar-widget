<p align="center">
  <img src="docs/icon-120.png" alt="Desktop Calendar Glass Icon" width="84" />
</p>

<h1 align="center">Desktop Calendar Glass</h1>

<p align="center">
  <strong>A pure native Windows Liquid Glass monthly Google Calendar desktop widget.</strong><br/>
  Zero Python · Zero WebView2 · Single native C# WPF process (~95 MB RAM, 0% idle CPU)
</p>

<p align="center">
  <a href="https://github.com/evev2345-cpu/google-calendar-widget/releases/latest/download/DesktopCalendarGlass-Windows.zip"><strong>Download v2.0.0 (Windows x64)</strong></a> ·
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/"><strong>Website</strong></a> ·
  <a href="README.ko.md"><strong>한국어 문서</strong></a> ·
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/privacy.html">Privacy Policy</a>
</p>

---

## Preview

<p align="center">
  <img src="docs/assets/preview-full.png" alt="Desktop Calendar Glass 3D Liquid Glass Preview" width="880" />
</p>

| Compact Color-Bar Mini Mode (`320×300`) | Live Liquid Glass Settings |
| :---: | :---: |
| <img src="docs/assets/preview-compact.png" alt="Compact Color-Bar Mini Mode" width="430" /> | <img src="docs/assets/preview-settings.png" alt="Live Settings Panel" width="430" /> |

---

## What's New in v2.0

Desktop Calendar Glass v2.0 is a complete rewrite in **pure native C# WPF (.NET 8)**:

| Metric | v1.0 (Python + WebView2) | v2.0 (Pure Native C# WPF) |
| --- | --- | --- |
| Processes | ~10 processes | **1 process** |
| Private RAM | ~392 MB | **~95 MB (-75%)** |
| Idle CPU | ~0.5–1% | **0.0%** |
| Prerequisites | Python + WebView2 | **None (self-contained `.exe`)** |

---

## Key Features

- **3D Liquid Glass & Classic Themes (Dark / Light)**: 3-layer beveled crystal rim, diagonal specular glass reflection, corner glints, inset-bar event cards, inverse readability halo for mixed bright/dark wallpapers, and customizable glass opacity & sheen.
- **Compact Color-Bar Mini Mode**: Shrink freely down to `320×300` — automatically switches to sleek color-only event bars while preserving 1-click day popovers.
- **Wallpaper Engine & Rainmeter Compatible**: Sits cleanly above animated wallpapers and strictly below all regular application windows (`HWND_BOTTOM`), passing clicks through to desktop icons (`SysListView32` hit-test protection).
- **1-Click Event Management**: Click any date cell to open the day popover, add new events (`+ Add Event`, all-day or timed), or delete events directly in Google Calendar.
- **Automatic Return to Desktop**: Clicking empty desktop space or switching to another app automatically closes the interactive overlay and returns to the clean calendar view.
- **8-Direction Move & Resize**: Unlock from Settings (`⚙`) or the system tray to drag from the header and resize smoothly from any edge or corner.
- **Independent Typography Scaling & i18n**: Adjust UI text size and Event text size independently (`75%–150%`) with optional auto-scale by window width, plus live Korean / English switching.
- **Multi-Account Google OAuth 2.0 PKCE + DPAPI**: Connect multiple Google accounts with local OAuth PKCE (`127.0.0.1:18420`), Windows DPAPI encrypted token storage (`data/tokens_v2.dpapi`), and offline calendar caching.

---

## Quick Start (Download Release)

1. Download and extract **[DesktopCalendarGlass-Windows.zip](https://github.com/evev2345-cpu/google-calendar-widget/releases/latest/download/DesktopCalendarGlass-Windows.zip)**.
2. Place your Google Cloud OAuth Desktop client JSON at `data\client_secret.json` (see [docs/GOOGLE_OAUTH_SETUP.md](docs/GOOGLE_OAUTH_SETUP.md)).
3. Run **`DesktopCalendarGlass.exe`**.
4. Click the bottom-right Settings button (`⚙`) → **`+ Add Google Account`** to sign in.

---

## Build from Source

Requires **.NET 8 SDK** on Windows 10/11:

```powershell
# Build Release
dotnet build native-wpf\DesktopCalendarGlass.csproj -c Release

# Run
.\native-wpf\bin\Release\net8.0-windows\DesktopCalendarGlass.exe

# Package self-contained single-file release zip
.\scripts\build-release.ps1
```

### Windows Auto-Start

```powershell
# Register Windows logon auto-start (Task Scheduler)
.\scripts\install-widget-autostart.ps1

# Remove auto-start
.\scripts\uninstall-widget-autostart.ps1
```

---

## Project Structure

```text
├── native-wpf/
│   ├── App.xaml / App.xaml.cs          # App lifecycle, tray icon, global mouse hook, overlay manager
│   ├── MainWindow.xaml / .xaml.cs      # Liquid Glass calendar UI, popovers, settings, 8-way resize
│   ├── Interop/Win32Desktop.cs         # Win32 DWM transparency, HWND_BOTTOM pinning, icon hit-test
│   ├── Services/
│   │   ├── GoogleAuthService.cs        # OAuth 2.0 PKCE + Windows DPAPI encrypted token store
│   │   ├── GoogleCalendarService.cs    # Multi-account sync, create/delete events, offline cache
│   │   └── I18nService.cs              # Korean / English localization loader
│   ├── Models/AppModels.cs             # Settings, geometry, calendar & event models
│   └── locales/                        # ko.json, en.json
├── scripts/
│   ├── build-release.ps1               # Self-contained single-file release packager
│   ├── install-widget-autostart.ps1    # Windows logon auto-start installer
│   └── uninstall-widget-autostart.ps1  # Auto-start remover
└── docs/                               # GitHub Pages landing site, Privacy Policy, OAuth guide
```

---

## Privacy & Security

- All OAuth tokens are encrypted locally with **Windows DPAPI** (`CurrentUser` scope) and stored only on your PC (`data/tokens_v2.dpapi`).
- The app communicates **only** with official Google APIs (`accounts.google.com`, `oauth2.googleapis.com`, `www.googleapis.com`). No third-party backend or telemetry.
- See [Privacy Policy](https://evev2345-cpu.github.io/google-calendar-widget/privacy.html) and [Terms of Service](https://evev2345-cpu.github.io/google-calendar-widget/terms.html).
