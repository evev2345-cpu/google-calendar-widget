<p align="center">
  <img src="docs/icon-120.png" width="96" height="96" alt="Desktop Calendar Glass Logo" />
</p>

<h1 align="center">Desktop Calendar Glass</h1>

<p align="center">
  A local-only transparent glass monthly <strong>Google Calendar desktop widget</strong> for Windows
</p>

<p align="center">
  <strong>English</strong> | <a href="README.ko.md">한국어</a>
</p>

<p align="center">
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/">Website</a> ·
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/privacy.html">Privacy Policy</a> ·
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/terms.html">Terms of Service</a> ·
  <a href="docs/GOOGLE_OAUTH_SETUP.md">OAuth Setup Guide</a>
</p>

---

## Screenshots

| Full-Size Calendar | Compact Widget | Settings Panel |
| :---: | :---: | :---: |
| ![Full Size](docs/assets/preview-full.png) | ![Compact Widget](docs/assets/preview-compact.png) | ![Settings Panel](docs/assets/preview-settings.png) |

---

## Features

- **Transparent Windows Desktop Widget (Clear Glass)**
  - Floats cleanly at desktop level (`pywebview` + `pystray` + Win32) on top of your existing wallpaper or live Wallpaper Engine scenes.
  - Customize **glass opacity**, **specular sheen**, **dark/light text tone**, **window move/resize lock**, and **80% centered reset** in real time.
- **Multi-Account Google Calendar Sync**
  - Connect multiple Google accounts (personal, school, work) and merge selected calendars into a single monthly view.
  - Automatic 5-minute background sync, manual refresh, multi-line event title wrapping, day detail popover, and dynamic `+N` overflow badges.
- **Independent Text Size Controls (CSS Variables, No Browser `zoom`)**
  - Adjust **Overall UI Text Size (`75%–150%`)** and **Event Title & Time Size (`75%–150%`)** independently.
  - Window resizing and text scaling operate independently by default, with an optional **Auto-scale with widget size** toggle.
- **Korean / English Internationalization (i18n)**
  - Switch between **Auto (System)**, **한국어**, and **English** live without reloading the page.
  - Uses `Intl.DateTimeFormat` for locale-native month headers, weekdays, dates, and clocks while keeping original Google Calendar event titles untouched.
- **100% Local-Only & Offline-Resilient**
  - The FastAPI companion backend binds strictly to `127.0.0.1:18420` — no external developer servers, analytics, or telemetry.
  - OAuth tokens are encrypted locally via Windows DPAPI (`CryptProtectData`), backed by a two-tier SQLite (WAL) + `localStorage` offline cache.

---

## Project Structure

```text
google-calendar-widget/
├── wallpaper/              # Widget & Wallpaper Engine frontend (HTML/CSS/JS)
│   ├── css/                # Design tokens (tokens.css) & responsive glass layout (calendar.css)
│   ├── js/                 # Calendar engine, renderer, settings drawer, i18n engine
│   └── locales/            # Translation bundles (ko.json, en.json)
├── widget/                 # Windows transparent desktop widget wrapper (pywebview + pystray + Win32)
├── backend/                # Python FastAPI local backend (127.0.0.1 only, multi-account OAuth/SQLite)
├── scripts/                # Launchers & Windows startup registration scripts
├── docs/                   # GitHub Pages site, Privacy Policy, Terms, setup guides
├── tests/                  # Automated pytest suite (security, cache, normalizer, sync, appearance API)
└── .gitignore              # Excludes secrets (.env, client_secret.json, token.dpapi, db, logs)
```

---

## Quick Start

### 1. Clone & Install Dependencies
```powershell
git clone https://github.com/evev2345-cpu/google-calendar-widget.git
cd google-calendar-widget
python -m venv .venv
.\.venv\Scripts\pip.exe install -r backend\requirements.txt
.\.venv\Scripts\pip.exe install -r widget\requirements.txt
```

### 2. Configure Google OAuth & Connect Accounts
1. Follow [`docs/GOOGLE_OAUTH_SETUP.md`](docs/GOOGLE_OAUTH_SETUP.md) to create a Desktop App OAuth client and place the JSON file at `data/client_secret.json`.
2. Start the local backend:
   ```bat
   scripts\start-backend.bat
   ```
3. Open **`http://127.0.0.1:18420/setup`** in your browser, click **+ Add Google Account**, and select the calendars you want to display.

### 3. Launch Desktop Widget & Autostart
- **Manual launch**: `scripts\start-widget.bat` (or windowless: `scripts\run-widget-hidden.vbs`)
- **Register Windows boot autostart** (backend + widget):
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\install-autostart.ps1 -StartNow
  powershell -ExecutionPolicy Bypass -File .\scripts\install-widget-autostart.ps1 -StartNow
  ```
- **Remove autostart**:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\uninstall-autostart.ps1
  powershell -ExecutionPolicy Bypass -File .\scripts\uninstall-widget-autostart.ps1
  ```
- **Controls**: Click the bottom-right `⚙` button or right-click the system tray icon to unlock drag/resize, adjust language/text size/glass texture, or open `/setup`.
- *(Optional)* Also works directly as a Wallpaper Engine Web Wallpaper: [`docs/WALLPAPER_ENGINE_SETUP.md`](docs/WALLPAPER_ENGINE_SETUP.md)

---

## Security Design

- The backend refuses to bind to any non-loopback host (`127.0.0.1` only).
- Requests only the read-only scope: `https://www.googleapis.com/auth/calendar.readonly`.
- OAuth tokens are encrypted at rest with Windows DPAPI in `data/token.dpapi` and are never exposed to the frontend or API responses.

---

## Running Tests

```powershell
.\.venv\Scripts\pytest.exe -v
```
