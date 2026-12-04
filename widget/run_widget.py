"""Desktop Calendar Glass — Native transparent Windows 11 desktop widget runner."""

from __future__ import annotations

import ctypes
import json
import logging
from logging.handlers import RotatingFileHandler
import os
from pathlib import Path
import subprocess
import sys
import threading
import time
import urllib.request
import webbrowser

# Must be set BEFORE importing webview to prevent white flash on WebView2 startup
os.environ["WEBVIEW2_DEFAULT_BACKGROUND_COLOR"] = "0x00000000"

if getattr(sys, "frozen", False):
    REPO_ROOT = Path(sys.executable).resolve().parent
else:
    REPO_ROOT = Path(__file__).resolve().parents[1]
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))

from PIL import Image, ImageDraw  # noqa: E402
import pystray  # noqa: E402
import webview  # noqa: E402

from widget import win32_acrylic as w32  # noqa: E402

WIDGET_TITLE = "Desktop Calendar Glass Widget"
BACKEND_HOST = "127.0.0.1"
BACKEND_PORT = int(os.environ.get("DCG_PORT", "18420"))
DATA_DIR = REPO_ROOT / "data"
LOG_DIR = REPO_ROOT / "logs"
APPEARANCE_PATH = DATA_DIR / "appearance.json"
GEOMETRY_PATH = DATA_DIR / "widget_window.json"
MUTEX_NAME = "Global\\DesktopCalendarGlassWidgetMutex"


def _setup_logging() -> logging.Logger:
    LOG_DIR.mkdir(parents=True, exist_ok=True)
    log_file = LOG_DIR / "widget.log"
    formatter = logging.Formatter("%(asctime)s [%(levelname)s] %(name)s: %(message)s")
    fh = RotatingFileHandler(log_file, maxBytes=1024 * 1024, backupCount=2, encoding="utf-8")
    fh.setFormatter(formatter)

    logger = logging.getLogger("dcg.widget")
    logger.setLevel(logging.INFO)
    logger.handlers.clear()
    logger.addHandler(fh)
    if sys.stdout is not None:
        sh = logging.StreamHandler(sys.stdout)
        sh.setFormatter(formatter)
        logger.addHandler(sh)
    return logger


def _acquire_single_instance_mutex() -> int | None:
    if sys.platform != "win32":
        return 1
    kernel32 = ctypes.windll.kernel32
    handle = kernel32.CreateMutexW(None, False, MUTEX_NAME)
    if not handle:
        return None
    if kernel32.GetLastError() == 183:  # ERROR_ALREADY_EXISTS
        kernel32.CloseHandle(handle)
        return None
    return int(handle)


def _backend_healthy() -> bool:
    url = f"http://{BACKEND_HOST}:{BACKEND_PORT}/api/health"
    try:
        with urllib.request.urlopen(url, timeout=1.5) as resp:
            return resp.status == 200
    except Exception:
        return False


def _start_embedded_backend(logger: logging.Logger) -> None:
    def _serve() -> None:
        try:
            import uvicorn
            from backend.app.config import Settings
            from backend.app.main import create_app

            settings = Settings()
            settings.ensure_runtime_dirs()
            app = create_app(settings)
            uvicorn.run(app, host=settings.host, port=settings.port, log_config=None)
        except Exception as exc:
            logger.exception("Embedded backend failed: %s", exc)

    thread = threading.Thread(target=_serve, name="dcg-embedded-backend", daemon=True)
    thread.start()


def _ensure_backend_running(logger: logging.Logger) -> None:
    if _backend_healthy():
        return

    if getattr(sys, "frozen", False):
        logger.info("Frozen mode: starting embedded FastAPI backend on %s:%s", BACKEND_HOST, BACKEND_PORT)
        _start_embedded_backend(logger)
    else:
        vbs = REPO_ROOT / "scripts" / "run-backend-hidden.vbs"
        runner = REPO_ROOT / "backend" / "run_server.py"
        pythonw = REPO_ROOT / ".venv" / "Scripts" / "pythonw.exe"
        python_exe = REPO_ROOT / ".venv" / "Scripts" / "python.exe"

        if vbs.is_file():
            logger.info("Backend offline; starting via run-backend-hidden.vbs")
            subprocess.Popen(["wscript.exe", str(vbs)], cwd=str(REPO_ROOT))
        elif runner.is_file():
            exe = pythonw if pythonw.is_file() else python_exe
            logger.info("Backend offline; starting %s", runner)
            creation = getattr(subprocess, "CREATE_NO_WINDOW", 0)
            subprocess.Popen([str(exe), str(runner)], cwd=str(REPO_ROOT), creationflags=creation)

    for _ in range(30):
        if _backend_healthy():
            return
        time.sleep(0.25)
    logger.warning("Backend did not respond within startup timeout; widget will fall back to local cache.")


def _default_geometry() -> dict[str, int]:
    left, top, work_w, work_h = w32.get_primary_work_area()
    width = int(work_w * 0.80)
    height = int(work_h * 0.86)
    x = left + (work_w - width) // 2
    y = top + (work_h - height) // 2
    return {"x": x, "y": y, "width": width, "height": height}


def _load_window_state() -> dict[str, object]:
    default = _default_geometry()
    result: dict[str, object] = {
        "x": default["x"],
        "y": default["y"],
        "width": default["width"],
        "height": default["height"],
        "mode": "desktop",
    }
    if not GEOMETRY_PATH.is_file():
        return result
    try:
        raw = json.loads(GEOMETRY_PATH.read_text(encoding="utf-8-sig"))
        result["x"] = int(raw["x"])
        result["y"] = int(raw["y"])
        result["width"] = max(720, int(raw["width"]))
        result["height"] = max(480, int(raw["height"]))
        # Always boot cleanly pinned behind desktop icons by default
        result["mode"] = "desktop"
        return result
    except Exception:
        return result


def _save_window_state(geom: dict[str, int], mode: str = "widget") -> None:
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    payload = {
        "x": int(geom["x"]),
        "y": int(geom["y"]),
        "width": max(720, int(geom["width"])),
        "height": max(480, int(geom["height"])),
        "mode": "desktop" if mode == "desktop" else "widget",
    }
    tmp = GEOMETRY_PATH.with_suffix(".tmp")
    tmp.write_text(json.dumps(payload, indent=2), encoding="utf-8")
    tmp.replace(GEOMETRY_PATH)


def _create_tray_image() -> Image.Image:
    size = 64
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    # Frosted dark-blue glass rounded square
    draw.rounded_rectangle([4, 6, 60, 60], radius=14, fill=(24, 34, 52, 235), outline=(147, 197, 253, 220), width=3)
    # Top calendar bar
    draw.rounded_rectangle([4, 6, 60, 22], radius=10, fill=(59, 130, 246, 230))
    # Minimal grid dots
    for row in (31, 41, 51):
        for col in (16, 28, 40, 50):
            color = (96, 165, 250, 255) if (row == 31 and col == 28) else (226, 232, 240, 210)
            draw.ellipse([col - 3, row - 3, col + 3, row + 3], fill=color)
    return img


def _load_initial_appearance() -> tuple[str, bool]:
    if APPEARANCE_PATH.is_file():
        try:
            raw = json.loads(APPEARANCE_PATH.read_text(encoding="utf-8"))
            backdrop = str(raw.get("widget_backdrop", "clear")).lower()
            if backdrop not in ("acrylic", "blur", "clear"):
                backdrop = "clear"
            dark_mode = raw.get("glass_tone", "dark") != "light"
            return backdrop, dark_mode
        except Exception:
            pass
    return "clear", True


class WidgetController:
    """Coordinates pywebview window lifecycle, Win32 Acrylic/Desktop Mode, and system tray."""

    def __init__(self, logger: logging.Logger, initial_state: dict[str, object]) -> None:
        self.logger = logger
        self.window: webview.Window | None = None
        self.tray: pystray.Icon | None = None
        self.hwnd: int = 0
        self.unlocked: bool = False
        self.mode: str = "desktop" if initial_state.get("mode") == "desktop" else "widget"
        self._desktop_parent_hwnd: int = 0
        self._last_screen_rect: tuple[int, int, int, int] = (
            int(initial_state["x"]),
            int(initial_state["y"]),
            int(initial_state["width"]),
            int(initial_state["height"]),
        )
        self._last_virtual_rect: tuple[int, int, int, int] = w32.get_virtual_screen_rect()
        self.backdrop_mode, self.dark_mode = _load_initial_appearance()
        self._closing: bool = False
        self._lock = threading.Lock()
        self._watchdog_started: bool = False
        self._hotspot_form = None
        self._hotspot_hwnd: int = 0
        self._last_mode_switch_ts: float = 0.0

    def _resolve_hwnd(self) -> int:
        if self.window is not None and getattr(self.window, "native", None) is not None:
            try:
                live = int(self.window.native.Handle.ToInt64())
                if live:
                    self.hwnd = live
                    return live
            except Exception:
                try:
                    live = int(self.window.native.Handle.ToInt32())
                    if live:
                        self.hwnd = live
                        return live
                except Exception:
                    pass
        if not self.hwnd:
            self.hwnd = w32.find_hwnd_by_title(WIDGET_TITLE)
        return self.hwnd

    def _run_on_ui_thread(self, fn) -> None:
        def _safe_fn() -> None:
            try:
                fn()
            except Exception as exc:
                self.logger.exception("UI thread callback failed: %s", exc)

        native = getattr(self.window, "native", None) if self.window else None
        if native is not None and hasattr(native, "BeginInvoke"):
            try:
                import System  # type: ignore

                native.BeginInvoke(System.Action(_safe_fn))
                return
            except Exception as exc:
                self.logger.debug("BeginInvoke fallback: %s", exc)
        _safe_fn()

    def _apply_native_styles(self) -> None:
        hwnd = self._resolve_hwnd()
        if not hwnd:
            self.logger.warning("Could not resolve widget HWND.")
            return
        native = getattr(self.window, "native", None)
        if native is not None:
            try:
                import System.Drawing as Drawing  # type: ignore

                native.BackColor = Drawing.Color.Black
            except Exception as exc:
                self.logger.debug("WinForms BackColor tweak skipped: %s", exc)

        w32.apply_toolwindow_style(hwnd)
        acrylic_ok = w32.apply_windows11_acrylic(
            hwnd,
            backdrop_mode=self.backdrop_mode,
            dark_mode=self.dark_mode,
        )
        if self.mode == "desktop":
            embedded, parent_hwnd, layout = w32.attach_to_desktop_mode(
                hwnd,
                self._last_screen_rect,
                backdrop_mode=self.backdrop_mode,
                dark_mode=self.dark_mode,
            )
            self._desktop_parent_hwnd = parent_hwnd
            self._last_virtual_rect = w32.get_virtual_screen_rect()
            self._ensure_hotspot(self._last_screen_rect)
            self.logger.info(
                "Applied Desktop Mode HWND=%s embedded=%s parent=%s layout=%s rect=%s",
                hwnd,
                embedded,
                parent_hwnd,
                layout,
                self._last_screen_rect,
            )
        else:
            self._hide_hotspot()
            rect = w32.get_window_rect(hwnd)
            if rect and rect[2] >= 300 and rect[3] >= 200:
                self._last_screen_rect = rect
            vis = bool(ctypes.windll.user32.IsWindowVisible(ctypes.wintypes.HWND(hwnd)))
            self.logger.info(
                "Applied Win32 styles HWND=%s visible=%s acrylic_ok=%s mode=%s rect=%s",
                hwnd,
                vis,
                acrylic_ok,
                self.backdrop_mode,
                rect,
            )

    def _ensure_hotspot(self, rect: tuple[int, int, int, int]) -> None:
        """Create/position a 46x46px invisible clickable overlay directly over the ⚙ button."""
        if sys.platform != "win32" or self._closing:
            return
        x, y, w, h = rect
        size = 46
        hx = int(x + w - 62)
        hy = int(y + h - 58)
        try:
            import System.Drawing as Drawing  # type: ignore
            import System.Windows.Forms as WinForms  # type: ignore

            if self._hotspot_form is None:
                form = WinForms.Form()
                form.FormBorderStyle = getattr(WinForms.FormBorderStyle, "None")
                form.ShowInTaskbar = False
                form.TopMost = False
                form.StartPosition = WinForms.FormStartPosition.Manual
                form.BackColor = Drawing.Color.Black
                form.Opacity = 0.02  # Visually invisible, 100% clickable on Windows
                form.Cursor = WinForms.Cursors.Hand
                form.Text = "DCG Settings Hotspot"
                form.Bounds = Drawing.Rectangle(hx, hy, size, size)

                def _on_click(_sender, _args):
                    threading.Thread(
                        target=self.open_settings_from_desktop,
                        name="dcg-hotspot-click",
                        daemon=True,
                    ).start()

                form.Click += _on_click
                form.Show()
                self._hotspot_form = form
                self._hotspot_hwnd = int(form.Handle.ToInt64())
                w32.apply_toolwindow_style(self._hotspot_hwnd)
            else:
                self._hotspot_form.Bounds = Drawing.Rectangle(hx, hy, size, size)
                if not self._hotspot_form.Visible:
                    self._hotspot_form.Show()

            if self._hotspot_hwnd:
                # Keep above desktop icons, strictly below normal application windows
                w32.send_to_desktop_bottom(self._hotspot_hwnd)
        except Exception as exc:
            self.logger.debug("Settings hotspot setup skipped: %s", exc)

    def _hide_hotspot(self) -> None:
        if self._hotspot_form is not None:
            try:
                self._hotspot_form.Hide()
            except Exception:
                pass

    def _destroy_hotspot(self) -> None:
        if self._hotspot_form is not None:
            try:
                self._hotspot_form.Close()
                self._hotspot_form.Dispose()
            except Exception:
                pass
            self._hotspot_form = None
            self._hotspot_hwnd = 0

    def open_settings_from_desktop(self) -> None:
        """Called when the user clicks the always-clickable ⚙ hotspot in Desktop Mode."""
        if self.mode != "widget":
            self.set_mode("widget")
        else:
            self.show_foreground()
        if self.window is not None:
            try:
                self.window.evaluate_js(
                    "window.DCG && window.DCG.openSettingsDrawer && window.DCG.openSettingsDrawer(true);"
                )
            except Exception:
                pass

    def _notify_js_mode(self) -> None:
        if self.window is None:
            return
        try:
            mode_js = "desktop" if self.mode == "desktop" else "widget"
            unlock_js = "true" if (self.unlocked and self.mode == "widget") else "false"
            self.window.evaluate_js(
                f"window.DCG && window.DCG.setWidgetMode && window.DCG.setWidgetMode('{mode_js}');"
                f"window.DCG && window.DCG.setWidgetUnlocked && window.DCG.setWidgetUnlocked({unlock_js});"
            )
        except Exception:
            pass

    def _update_tray_visuals(self) -> None:
        if self.tray is None:
            return
        try:
            self.tray.title = "Desktop Calendar Glass"
            self.tray.update_menu()
        except Exception:
            pass

    def _capture_current_screen_rect(self, hwnd: int) -> tuple[int, int, int, int]:
        rect = w32.get_window_rect(hwnd)
        if rect and rect[2] >= 300 and rect[3] >= 200:
            self._last_screen_rect = rect
        return self._last_screen_rect

    def set_mode(self, target_mode: str, *, persist: bool = True) -> str:
        normalized = "desktop" if str(target_mode).lower() == "desktop" else "widget"
        with self._lock:
            hwnd = self._resolve_hwnd()
            if not hwnd:
                self.mode = normalized
                return self.mode

            rect = self._capture_current_screen_rect(hwnd)
            prev_parent = self._desktop_parent_hwnd

            if normalized == "desktop":
                self.unlocked = False
                self.mode = "desktop"

                def _do_attach() -> None:
                    embedded, parent_hwnd, layout = w32.attach_to_desktop_mode(
                        hwnd,
                        rect,
                        backdrop_mode=self.backdrop_mode,
                        dark_mode=self.dark_mode,
                    )
                    self._desktop_parent_hwnd = parent_hwnd
                    self._last_virtual_rect = w32.get_virtual_screen_rect()
                    self._ensure_hotspot(rect)
                    self.logger.info(
                        "Switched to Desktop Mode HWND=%s embedded=%s parent=%s layout=%s rect=%s",
                        hwnd,
                        embedded,
                        parent_hwnd,
                        layout,
                        rect,
                    )

                self._run_on_ui_thread(_do_attach)
            else:
                self.mode = "widget"
                self._desktop_parent_hwnd = 0
                self._last_mode_switch_ts = time.monotonic()

                def _do_detach() -> None:
                    self._hide_hotspot()
                    w32.detach_from_desktop_mode(
                        hwnd,
                        rect,
                        prev_parent=prev_parent,
                        backdrop_mode=self.backdrop_mode,
                        dark_mode=self.dark_mode,
                        bring_front=True,
                    )
                    self.logger.info("Switched to Widget Mode HWND=%s rect=%s", hwnd, rect)

                self._run_on_ui_thread(_do_detach)

            if persist:
                x, y, w, h = rect
                _save_window_state({"x": x, "y": y, "width": w, "height": h}, self.mode)

            self._notify_js_mode()
            self._update_tray_visuals()
            return self.mode

    def toggle_desktop_pin(self, _icon=None, _item=None) -> None:
        if self.mode == "desktop":
            self.set_mode("widget")
        else:
            self.set_mode("desktop")

    def switch_to_widget_mode(self, _icon=None, _item=None) -> None:
        if self.mode != "widget":
            self.set_mode("widget")
        else:
            self.show_foreground()

    def switch_to_desktop_mode(self, _icon=None, _item=None) -> None:
        self.set_mode("desktop")

    def _start_desktop_watchdog(self) -> None:
        if self._watchdog_started:
            return
        self._watchdog_started = True

        def _watch() -> None:
            while not self._closing:
                time.sleep(3.0)
                if self._closing or self.mode != "desktop":
                    continue
                hwnd = self._resolve_hwnd()
                if not hwnd:
                    continue

                needs_reattach = False
                reason = ""
                parent = self._desktop_parent_hwnd
                if parent and not w32.is_window_valid(parent):
                    needs_reattach = True
                    reason = "explorer_restarted"
                elif parent and w32.get_parent_hwnd(hwnd) != parent:
                    needs_reattach = True
                    reason = "parent_detached"
                else:
                    cur_vrect = w32.get_virtual_screen_rect()
                    if cur_vrect != self._last_virtual_rect:
                        needs_reattach = True
                        reason = f"display_changed:{self._last_virtual_rect}->{cur_vrect}"

                if needs_reattach:
                    self.logger.warning("Desktop Mode recovery triggered (%s); waiting for shell...", reason)
                    time.sleep(1.2)
                    if not self._closing and self.mode == "desktop":
                        self.set_mode("desktop", persist=False)

        threading.Thread(target=_watch, name="dcg-desktop-watchdog", daemon=True).start()

    def set_backdrop(self, mode: str, dark_mode: bool | None = None) -> bool:
        cleaned = str(mode or "acrylic").lower()
        if cleaned not in ("acrylic", "blur", "clear"):
            cleaned = "acrylic"
        self.backdrop_mode = cleaned
        if dark_mode is not None:
            self.dark_mode = bool(dark_mode)
        hwnd = self._resolve_hwnd()
        if hwnd:
            self._run_on_ui_thread(
                lambda: w32.apply_windows11_acrylic(
                    hwnd,
                    backdrop_mode=self.backdrop_mode,
                    dark_mode=self.dark_mode,
                )
            )
        return True

    def _hook_winforms_events(self) -> None:
        native = getattr(self.window, "native", None)
        if native is None:
            return

        def _on_deactivate(_sender, _args):
            if self.mode != "widget" or self.unlocked or self._closing:
                return
            # Ignore focus transitions right after popping forward from hotspot/tray
            if time.monotonic() - self._last_mode_switch_ts < 1.0:
                return

            def _auto_pin() -> None:
                time.sleep(0.15)
                if (
                    self.mode == "widget"
                    and not self.unlocked
                    and not self._closing
                    and time.monotonic() - self._last_mode_switch_ts >= 1.0
                ):
                    self.set_mode("desktop", persist=False)

            threading.Thread(target=_auto_pin, name="dcg-auto-pin", daemon=True).start()

        def _on_size_changed(_sender, _args):
            if self.mode == "widget" and not self.unlocked and not self._closing:
                try:
                    import System.Windows.Forms as WinForms  # type: ignore

                    if native.WindowState == WinForms.FormWindowState.Minimized:
                        native.WindowState = WinForms.FormWindowState.Normal
                except Exception:
                    pass

        try:
            native.Deactivate += _on_deactivate
            native.SizeChanged += _on_size_changed
        except Exception as exc:
            self.logger.debug("WinForms lifecycle hook skipped: %s", exc)

    def on_shown(self) -> None:
        self._run_on_ui_thread(self._apply_native_styles)
        self._run_on_ui_thread(self._hook_winforms_events)
        self._start_desktop_watchdog()

    def on_loaded(self) -> None:
        if self.window is not None:
            try:
                self.window.show()
            except Exception:
                pass
        self._run_on_ui_thread(self._apply_native_styles)
        self._notify_js_mode()
        self._update_tray_visuals()

    def show_foreground(self, _icon=None, _item=None) -> None:
        if self.mode == "desktop":
            self.set_mode("widget")
            return
        if self.window is not None:
            try:
                self.window.show()
            except Exception:
                pass
        hwnd = self._resolve_hwnd()
        self._run_on_ui_thread(lambda: w32.bring_to_front(hwnd))

    def start_drag(self) -> None:
        if self.mode != "widget" or not self.unlocked:
            return
        hwnd = self._resolve_hwnd()
        self._run_on_ui_thread(lambda: w32.begin_system_drag(hwnd))

    def start_resize(self) -> None:
        if self.mode != "widget" or not self.unlocked:
            return
        hwnd = self._resolve_hwnd()
        self._run_on_ui_thread(lambda: w32.begin_system_resize(hwnd))

    def toggle_unlock(self, _icon=None, _item=None) -> None:
        if self.mode == "desktop":
            self.set_mode("widget")
        self.unlocked = not self.unlocked
        hwnd = self._resolve_hwnd()
        if self.unlocked:
            self._run_on_ui_thread(lambda: w32.bring_to_front(hwnd))
        else:
            rect = self._capture_current_screen_rect(hwnd)
            x, y, w, h = rect
            _save_window_state({"x": x, "y": y, "width": w, "height": h}, self.mode)
            self._run_on_ui_thread(lambda: w32.send_to_desktop_bottom(hwnd))

        self._notify_js_mode()
        self._update_tray_visuals()

    def reset_position(self, _icon=None, _item=None) -> None:
        geom = _default_geometry()
        self._last_screen_rect = (geom["x"], geom["y"], geom["width"], geom["height"])
        _save_window_state(geom, self.mode)
        hwnd = self._resolve_hwnd()
        if self.mode == "desktop":
            self.set_mode("desktop", persist=False)
        else:
            self._run_on_ui_thread(
                lambda: w32.set_window_rect(hwnd, geom["x"], geom["y"], geom["width"], geom["height"])
            )

    def open_setup(self, _icon=None, _item=None) -> None:
        webbrowser.open(f"http://{BACKEND_HOST}:{BACKEND_PORT}/setup")

    def trigger_sync_now(self, _icon=None, _item=None) -> None:
        def _sync() -> None:
            url = f"http://{BACKEND_HOST}:{BACKEND_PORT}/api/sync"
            try:
                req = urllib.request.Request(url, method="POST")
                with urllib.request.urlopen(req, timeout=15):
                    pass
                self.logger.info("Manual sync triggered from system tray.")
            except Exception as exc:
                self.logger.warning("Tray sync request failed: %s", exc)
            if self.window is not None:
                try:
                    self.window.evaluate_js(
                        "window.DCG && window.DCG.refreshCalendar && window.DCG.refreshCalendar();"
                    )
                except Exception:
                    pass

        threading.Thread(target=_sync, name="dcg-tray-sync", daemon=True).start()

    def reload_widget(self, _icon=None, _item=None) -> None:
        if self.window is not None:
            try:
                self.window.evaluate_js("window.location.reload();")
            except Exception:
                pass

    def quit_widget(self, _icon=None, _item=None) -> None:
        self._closing = True
        hwnd = self._resolve_hwnd()
        rect = self._capture_current_screen_rect(hwnd)
        x, y, w, h = rect
        _save_window_state({"x": x, "y": y, "width": w, "height": h}, self.mode)

        parent = self._desktop_parent_hwnd
        self._desktop_parent_hwnd = 0
        if hwnd:
            def _cleanup() -> None:
                self._destroy_hotspot()
                w32.cleanup_desktop_window(hwnd, parent)

            self._run_on_ui_thread(_cleanup)
            time.sleep(0.08)

        if self.tray is not None:
            try:
                self.tray.stop()
            except Exception:
                pass
        if self.window is not None:
            try:
                self.window.destroy()
            except Exception:
                pass

    def start_tray(self) -> None:
        menu = pystray.Menu(
            pystray.MenuItem(
                lambda _item: "달력 앞으로 열기" if self.mode == "desktop" else "바탕화면으로 고정",
                self.toggle_desktop_pin,
                default=True,
            ),
            pystray.MenuItem(
                "위치 · 크기 조절",
                self.toggle_unlock,
                checked=lambda _item: self.unlocked and self.mode == "widget",
            ),
            pystray.MenuItem("기본 위치로 복원 (중앙 80%)", self.reset_position),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("Google 연결 설정", self.open_setup),
            pystray.MenuItem("지금 동기화", self.trigger_sync_now),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("프로그램 종료", self.quit_widget),
        )
        self.tray = pystray.Icon(
            "DesktopCalendarGlassWidget",
            _create_tray_image(),
            "Desktop Calendar Glass",
            menu,
        )
        threading.Thread(target=self.tray.run, daemon=True).start()


class WidgetJsApi:
    """Exposed to JS as window.pywebview.api."""

    def __init__(self, controller: WidgetController) -> None:
        self._controller = controller

    def start_drag(self) -> None:
        self._controller.start_drag()

    def start_resize(self) -> None:
        self._controller.start_resize()

    def set_backdrop(self, mode: str, dark_mode: bool | None = None) -> bool:
        return self._controller.set_backdrop(mode, dark_mode=dark_mode)

    def set_mode(self, mode: str) -> str:
        return self._controller.set_mode(mode)

    def toggle_unlock(self) -> bool:
        self._controller.toggle_unlock()
        return self._controller.unlocked

    def reset_position(self) -> None:
        self._controller.reset_position()

    def open_setup(self) -> None:
        self._controller.open_setup()

    def get_widget_state(self) -> dict[str, object]:
        return {
            "unlocked": self._controller.unlocked,
            "backdrop": self._controller.backdrop_mode,
            "mode": self._controller.mode,
        }


def main() -> int:
    logger = _setup_logging()

    def _log_uncaught(exc_type, exc_value, exc_tb) -> None:
        logger.error("Uncaught exception", exc_info=(exc_type, exc_value, exc_tb))

    sys.excepthook = _log_uncaught
    if hasattr(threading, "excepthook"):
        threading.excepthook = lambda args: logger.error(
            "Uncaught thread exception", exc_info=(args.exc_type, args.exc_value, args.exc_traceback)
        )

    mutex = _acquire_single_instance_mutex()
    if mutex is None:
        logger.info("Widget is already running. Exiting cleanly.")
        return 0

    _ensure_backend_running(logger)
    initial_state = _load_window_state()
    controller = WidgetController(logger, initial_state)
    js_api = WidgetJsApi(controller)

    url = f"http://{BACKEND_HOST}:{BACKEND_PORT}/?widget=1"
    window = webview.create_window(
        title=WIDGET_TITLE,
        url=url,
        x=int(initial_state["x"]),
        y=int(initial_state["y"]),
        width=int(initial_state["width"]),
        height=int(initial_state["height"]),
        frameless=True,
        transparent=True,
        on_top=False,
        easy_drag=False,
        resizable=True,
        js_api=js_api,
    )
    controller.window = window
    window.events.shown += controller.on_shown
    window.events.loaded += controller.on_loaded
    controller.start_tray()

    try:
        webview.start(gui="edgechromium", debug=False)
    finally:
        controller._closing = True
        if controller.tray is not None:
            try:
                controller.tray.stop()
            except Exception:
                pass
        if sys.platform == "win32" and mutex:
            ctypes.windll.kernel32.CloseHandle(ctypes.wintypes.HANDLE(mutex))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
