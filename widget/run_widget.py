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


def _load_geometry() -> dict[str, int]:
    default = _default_geometry()
    if not GEOMETRY_PATH.is_file():
        return default
    try:
        raw = json.loads(GEOMETRY_PATH.read_text(encoding="utf-8"))
        x = int(raw["x"])
        y = int(raw["y"])
        width = max(720, int(raw["width"]))
        height = max(480, int(raw["height"]))
        return {"x": x, "y": y, "width": width, "height": height}
    except Exception:
        return default


def _save_geometry(geom: dict[str, int]) -> None:
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    tmp = GEOMETRY_PATH.with_suffix(".tmp")
    tmp.write_text(json.dumps(geom, indent=2), encoding="utf-8")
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
    """Coordinates pywebview window lifecycle, Win32 Acrylic styling, and system tray."""

    def __init__(self, logger: logging.Logger) -> None:
        self.logger = logger
        self.window: webview.Window | None = None
        self.tray: pystray.Icon | None = None
        self.hwnd: int = 0
        self.unlocked: bool = False
        self.backdrop_mode, self.dark_mode = _load_initial_appearance()
        self._closing: bool = False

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
        native = getattr(self.window, "native", None) if self.window else None
        if native is not None and hasattr(native, "BeginInvoke"):
            try:
                import System  # type: ignore

                native.BeginInvoke(System.Action(fn))
                return
            except Exception:
                pass
        fn()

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
        if not self.unlocked:
            w32.send_to_desktop_bottom(hwnd)
        rect = w32.get_window_rect(hwnd)
        vis = bool(ctypes.windll.user32.IsWindowVisible(ctypes.wintypes.HWND(hwnd)))
        self.logger.info(
            "Applied Win32 styles HWND=%s visible=%s acrylic_ok=%s mode=%s rect=%s",
            hwnd,
            vis,
            acrylic_ok,
            self.backdrop_mode,
            rect,
        )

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
            if not self.unlocked and not self._closing:
                hwnd = self._resolve_hwnd()
                w32.send_to_desktop_bottom(hwnd)

        def _on_size_changed(_sender, _args):
            if not self.unlocked and not self._closing:
                try:
                    import System.Windows.Forms as WinForms  # type: ignore

                    if native.WindowState == WinForms.FormWindowState.Minimized:
                        native.WindowState = WinForms.FormWindowState.Normal
                        w32.send_to_desktop_bottom(self._resolve_hwnd())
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

    def on_loaded(self) -> None:
        if self.window is not None:
            try:
                self.window.show()
            except Exception:
                pass
        self._run_on_ui_thread(self._apply_native_styles)

    def show_foreground(self, _icon=None, _item=None) -> None:
        if self.window is not None:
            try:
                self.window.show()
            except Exception:
                pass
        hwnd = self._resolve_hwnd()
        self._run_on_ui_thread(lambda: w32.bring_to_front(hwnd))

    def start_drag(self) -> None:
        if not self.unlocked:
            return
        hwnd = self._resolve_hwnd()
        self._run_on_ui_thread(lambda: w32.begin_system_drag(hwnd))

    def start_resize(self) -> None:
        if not self.unlocked:
            return
        hwnd = self._resolve_hwnd()
        self._run_on_ui_thread(lambda: w32.begin_system_resize(hwnd))

    def toggle_unlock(self, _icon=None, _item=None) -> None:
        self.unlocked = not self.unlocked
        hwnd = self._resolve_hwnd()
        if self.unlocked:
            self._run_on_ui_thread(lambda: w32.bring_to_front(hwnd))
        else:
            rect = w32.get_window_rect(hwnd)
            if rect:
                x, y, w, h = rect
                _save_geometry({"x": x, "y": y, "width": w, "height": h})
            self._run_on_ui_thread(lambda: w32.send_to_desktop_bottom(hwnd))

        if self.window is not None:
            try:
                flag = "true" if self.unlocked else "false"
                self.window.evaluate_js(
                    f"window.DCG && window.DCG.setWidgetUnlocked && window.DCG.setWidgetUnlocked({flag});"
                )
            except Exception:
                pass
        if self.tray is not None:
            self.tray.update_menu()

    def reset_position(self, _icon=None, _item=None) -> None:
        geom = _default_geometry()
        _save_geometry(geom)
        hwnd = self._resolve_hwnd()
        self._run_on_ui_thread(
            lambda: w32.set_window_rect(hwnd, geom["x"], geom["y"], geom["width"], geom["height"])
        )

    def open_setup(self, _icon=None, _item=None) -> None:
        webbrowser.open(f"http://{BACKEND_HOST}:{BACKEND_PORT}/setup")

    def reload_widget(self, _icon=None, _item=None) -> None:
        if self.window is not None:
            try:
                self.window.evaluate_js("window.location.reload();")
            except Exception:
                pass

    def quit_widget(self, _icon=None, _item=None) -> None:
        self._closing = True
        hwnd = self._resolve_hwnd()
        rect = w32.get_window_rect(hwnd)
        if rect:
            x, y, w, h = rect
            _save_geometry({"x": x, "y": y, "width": w, "height": h})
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
            pystray.MenuItem("위젯 앞으로 보기", self.show_foreground),
            pystray.MenuItem(
                "이동 / 크기 조절 모드",
                self.toggle_unlock,
                checked=lambda _item: self.unlocked,
            ),
            pystray.MenuItem("기본 위치로 복원 (중앙 80%)", self.reset_position),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("설정 열기 (/setup)", self.open_setup),
            pystray.MenuItem("새로고침", self.reload_widget),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("종료", self.quit_widget),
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
        }


def main() -> int:
    logger = _setup_logging()
    mutex = _acquire_single_instance_mutex()
    if mutex is None:
        logger.info("Widget is already running. Exiting cleanly.")
        return 0

    _ensure_backend_running(logger)
    geom = _load_geometry()
    controller = WidgetController(logger)
    js_api = WidgetJsApi(controller)

    url = f"http://{BACKEND_HOST}:{BACKEND_PORT}/?widget=1"
    window = webview.create_window(
        title=WIDGET_TITLE,
        url=url,
        x=geom["x"],
        y=geom["y"],
        width=geom["width"],
        height=geom["height"],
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
