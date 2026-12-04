"""Win32 and Windows 11 DWM helpers for transparent Acrylic desktop widget."""

from __future__ import annotations

import ctypes
from ctypes import wintypes
import sys

# Window style constants
GWL_STYLE = -16
GWL_EXSTYLE = -20
WS_POPUP = 0x80000000
WS_CHILD = 0x40000000
WS_VISIBLE = 0x10000000
WS_EX_TRANSPARENT = 0x00000020
WS_EX_TOOLWINDOW = 0x00000080
WS_EX_APPWINDOW = 0x00040000
WS_EX_NOACTIVATE = 0x08000000

# SetWindowPos constants
HWND_BOTTOM = 1
HWND_TOP = 0
SWP_NOSIZE = 0x0001
SWP_NOMOVE = 0x0002
SWP_NOZORDER = 0x0004
SWP_NOACTIVATE = 0x0010
SWP_FRAMECHANGED = 0x0020
SWP_SHOWWINDOW = 0x0040

# Virtual screen metrics (multi-monitor)
SM_XVIRTUALSCREEN = 76
SM_YVIRTUALSCREEN = 77
SM_CXVIRTUALSCREEN = 78
SM_CYVIRTUALSCREEN = 79

# Progman WorkerW spawn message
WM_SPAWN_WORKERW = 0x052C
SMTO_NORMAL = 0x0000

# Drag / resize message constants
WM_NCLBUTTONDOWN = 0x00A1
HTCAPTION = 2
HTBOTTOMRIGHT = 17

# SystemParametersInfo work area
SPI_GETWORKAREA = 0x0030

# DWM attributes (Windows 11)
DWMWA_USE_IMMERSIVE_DARK_MODE = 20
DWMWA_WINDOW_CORNER_PREFERENCE = 33
DWMWCP_ROUND = 2
DWMWA_SYSTEMBACKDROP_TYPE = 38
DWMSBT_NONE = 1
DWMSBT_TRANSIENTWINDOW = 3  # Windows 11 Acrylic


class _MARGINS(ctypes.Structure):
    _fields_ = [
        ("cxLeftWidth", ctypes.c_int),
        ("cxRightWidth", ctypes.c_int),
        ("cyTopHeight", ctypes.c_int),
        ("cyBottomHeight", ctypes.c_int),
    ]


class _ACCENT_POLICY(ctypes.Structure):
    _fields_ = [
        ("AccentState", ctypes.c_int),
        ("AccentFlags", ctypes.c_int),
        ("GradientColor", ctypes.c_uint32),
        ("AnimationId", ctypes.c_int),
    ]


class _WINDOWCOMPOSITIONATTRIBDATA(ctypes.Structure):
    _fields_ = [
        ("Attribute", ctypes.c_int),
        ("Data", ctypes.POINTER(_ACCENT_POLICY)),
        ("SizeOfData", ctypes.c_size_t),
    ]


def _user32():
    return ctypes.windll.user32


def _dwmapi():
    return ctypes.windll.dwmapi


def get_primary_work_area() -> tuple[int, int, int, int]:
    """Return (left, top, width, height) of the primary monitor work area."""
    if sys.platform != "win32":
        return 0, 0, 1920, 1080
    rect = wintypes.RECT()
    ok = _user32().SystemParametersInfoW(SPI_GETWORKAREA, 0, ctypes.byref(rect), 0)
    if not ok:
        return 0, 0, 1920, 1080
    return rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top


def get_window_rect(hwnd: int) -> tuple[int, int, int, int] | None:
    if sys.platform != "win32" or not hwnd:
        return None
    rect = wintypes.RECT()
    if not _user32().GetWindowRect(wintypes.HWND(hwnd), ctypes.byref(rect)):
        return None
    return rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top


def set_window_rect(hwnd: int, x: int, y: int, width: int, height: int) -> None:
    if sys.platform != "win32" or not hwnd:
        return
    _user32().SetWindowPos(
        wintypes.HWND(hwnd),
        wintypes.HWND(HWND_BOTTOM),
        int(x),
        int(y),
        int(width),
        int(height),
        SWP_NOACTIVATE,
    )


def find_hwnd_by_title(title: str) -> int:
    if sys.platform != "win32":
        return 0
    return int(_user32().FindWindowW(None, title) or 0)


def apply_toolwindow_style(hwnd: int) -> None:
    """Hide widget from Windows Taskbar and Alt+Tab switcher."""
    if sys.platform != "win32" or not hwnd:
        return
    user32 = _user32()
    ex_style = user32.GetWindowLongW(wintypes.HWND(hwnd), GWL_EXSTYLE)
    new_style = (ex_style | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW
    user32.SetWindowLongW(wintypes.HWND(hwnd), GWL_EXSTYLE, new_style)
    user32.SetWindowPos(
        wintypes.HWND(hwnd),
        wintypes.HWND(0),
        0,
        0,
        0,
        0,
        SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED,
    )


def apply_windows11_acrylic(
    hwnd: int,
    *,
    backdrop_mode: str = "acrylic",
    dark_mode: bool = True,
) -> bool:
    """Enable full-client transparency and always-on DWM Acrylic/Blur behind WebView2.

    Uses DWMSBT_NONE + SetWindowCompositionAttribute so unfocused desktop widgets do NOT
    fall back to Windows 11's solid gray inactive window backdrop.
    """
    if sys.platform != "win32" or not hwnd:
        return False

    dwmapi = _dwmapi()
    user32 = _user32()
    h = wintypes.HWND(hwnd)

    # Extend DWM sheet glass across the entire client area
    margins = _MARGINS(-1, -1, -1, -1)
    dwmapi.DwmExtendFrameIntoClientArea(h, ctypes.byref(margins))

    # Native Windows 11 rounded corners
    corner = ctypes.c_int(DWMWCP_ROUND)
    dwmapi.DwmSetWindowAttribute(
        h, DWMWA_WINDOW_CORNER_PREFERENCE, ctypes.byref(corner), ctypes.sizeof(corner)
    )

    dark_val = ctypes.c_int(1 if dark_mode else 0)
    dwmapi.DwmSetWindowAttribute(
        h, DWMWA_USE_IMMERSIVE_DARK_MODE, ctypes.byref(dark_val), ctypes.sizeof(dark_val)
    )

    # Disable focus-dependent system backdrop so inactive desktop window never turns gray
    none_backdrop = ctypes.c_int(DWMSBT_NONE)
    dwmapi.DwmSetWindowAttribute(
        h, DWMWA_SYSTEMBACKDROP_TYPE, ctypes.byref(none_backdrop), ctypes.sizeof(none_backdrop)
    )

    # Always use crystal-clear DWM sheet glass so WebView2 alpha composites cleanly
    # over live desktop / Wallpaper Engine backgrounds without dark muddy tinting.
    try:
        user32.SetWindowCompositionAttribute.argtypes = [
            wintypes.HWND,
            ctypes.POINTER(_WINDOWCOMPOSITIONATTRIBDATA),
        ]
        user32.SetWindowCompositionAttribute.restype = wintypes.BOOL

        accent = _ACCENT_POLICY(
            AccentState=0,  # ACCENT_DISABLED (pure crystal-clear glass)
            AccentFlags=0,
            GradientColor=0x00000000,
            AnimationId=0,
        )
        data = _WINDOWCOMPOSITIONATTRIBDATA(
            Attribute=19,  # WCA_ACCENT_POLICY
            Data=ctypes.pointer(accent),
            SizeOfData=ctypes.sizeof(accent),
        )
        return bool(user32.SetWindowCompositionAttribute(h, ctypes.byref(data)))
    except Exception:
        return False


def send_to_desktop_bottom(hwnd: int) -> None:
    """Keep the widget pinned below regular application windows."""
    if sys.platform != "win32" or not hwnd:
        return
    _user32().SetWindowPos(
        wintypes.HWND(hwnd),
        wintypes.HWND(HWND_BOTTOM),
        0,
        0,
        0,
        0,
        SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
    )


def bring_to_front(hwnd: int) -> None:
    if sys.platform != "win32" or not hwnd:
        return
    _user32().SetWindowPos(
        wintypes.HWND(hwnd),
        wintypes.HWND(HWND_TOP),
        0,
        0,
        0,
        0,
        SWP_NOMOVE | SWP_NOSIZE,
    )


def begin_system_drag(hwnd: int) -> None:
    if sys.platform != "win32" or not hwnd:
        return
    user32 = _user32()
    user32.ReleaseCapture()
    user32.SendMessageW(wintypes.HWND(hwnd), WM_NCLBUTTONDOWN, HTCAPTION, 0)


def begin_system_resize(hwnd: int) -> None:
    if sys.platform != "win32" or not hwnd:
        return
    user32 = _user32()
    user32.ReleaseCapture()
    user32.SendMessageW(wintypes.HWND(hwnd), WM_NCLBUTTONDOWN, HTBOTTOMRIGHT, 0)


def is_window_valid(hwnd: int) -> bool:
    if sys.platform != "win32" or not hwnd:
        return False
    return bool(_user32().IsWindow(wintypes.HWND(hwnd)))


def get_parent_hwnd(hwnd: int) -> int:
    if sys.platform != "win32" or not hwnd:
        return 0
    # GA_PARENT (1) returns the actual parent window even for WS_POPUP windows
    return int(_user32().GetAncestor(wintypes.HWND(hwnd), 1) or 0)


def get_virtual_screen_rect() -> tuple[int, int, int, int]:
    """Return (left, top, width, height) of the entire virtual multi-monitor desktop."""
    if sys.platform != "win32":
        return 0, 0, 1920, 1080
    user32 = _user32()
    x = int(user32.GetSystemMetrics(SM_XVIRTUALSCREEN))
    y = int(user32.GetSystemMetrics(SM_YVIRTUALSCREEN))
    w = int(user32.GetSystemMetrics(SM_CXVIRTUALSCREEN)) or 1920
    h = int(user32.GetSystemMetrics(SM_CYVIRTUALSCREEN)) or 1080
    return x, y, w, h


def find_desktop_workerw() -> tuple[int, str]:
    """Locate the WorkerW surface behind desktop icons (SHELLDLL_DefView).

    Supports both:
    - Windows 11 24H2 / 26100+ raised desktop (WorkerW is a child of Progman behind SHELLDLL_DefView)
    - Windows 10 & Windows 11 <= 23H2 classic desktop (sibling top-level WorkerW behind SHELLDLL_DefView)
    Also remains compatible with Wallpaper Engine, which renders inside the same WorkerW layer.
    """
    if sys.platform != "win32":
        return 0, "non_win32"

    user32 = _user32()
    progman = int(user32.FindWindowW("Progman", None) or 0)
    if not progman:
        return 0, "no_progman"

    # Trigger WorkerW creation (idempotent if already spawned by Windows or Wallpaper Engine)
    result = ctypes.c_void_p(0)
    user32.SendMessageTimeoutW(
        wintypes.HWND(progman),
        WM_SPAWN_WORKERW,
        wintypes.WPARAM(0xD),
        wintypes.LPARAM(0x1),
        SMTO_NORMAL,
        1000,
        ctypes.byref(result),
    )

    # 1. Check Windows 11 24H2+ raised desktop layout (SHELLDLL_DefView + WorkerW both under Progman)
    defview_in_progman = int(
        user32.FindWindowExW(wintypes.HWND(progman), wintypes.HWND(0), "SHELLDLL_DefView", None) or 0
    )
    if defview_in_progman:
        worker_child = int(
            user32.FindWindowExW(
                wintypes.HWND(progman), wintypes.HWND(defview_in_progman), "WorkerW", None
            )
            or 0
        )
        if not worker_child:
            worker_child = int(
                user32.FindWindowExW(wintypes.HWND(progman), wintypes.HWND(0), "WorkerW", None) or 0
            )
        if worker_child:
            return worker_child, "win11_raised_workerw"

    # 2. Classic Windows 10 / Windows 11 <= 23H2 layout (top-level WorkerW sibling behind SHELLDLL_DefView)
    found_workerw = [0]
    WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def _enum_cb(top_hwnd: int, _lparam: int) -> bool:
        defview = user32.FindWindowExW(wintypes.HWND(top_hwnd), wintypes.HWND(0), "SHELLDLL_DefView", None)
        if defview:
            sibling = user32.FindWindowExW(wintypes.HWND(0), wintypes.HWND(top_hwnd), "WorkerW", None)
            if sibling:
                found_workerw[0] = int(sibling)
                return False
        return True

    user32.EnumWindows(WNDENUMPROC(_enum_cb), 0)
    if found_workerw[0]:
        return found_workerw[0], "classic_sibling_workerw"

    # 3. Fallback: Progman itself if SHELLDLL_DefView was moved to a top-level WorkerW
    if not defview_in_progman:
        return progman, "progman_fallback"

    return 0, "workerw_not_found"


def attach_to_desktop_mode(
    hwnd: int,
    screen_rect: tuple[int, int, int, int],
    *,
    backdrop_mode: str = "clear",
    dark_mode: bool = True,
) -> tuple[bool, int, str]:
    """Embed widget behind desktop icons in view-only click-through mode.

    Returns (embedded_in_workerw, parent_hwnd, layout_tag).
    Preserves exact screen coordinates across multi-monitor / negative-offset setups.
    """
    if sys.platform != "win32" or not hwnd:
        return False, 0, "invalid_hwnd"

    user32 = _user32()
    h = wintypes.HWND(hwnd)
    x, y, w, h_px = (int(screen_rect[0]), int(screen_rect[1]), int(screen_rect[2]), int(screen_rect[3]))

    workerw, layout = find_desktop_workerw()

    # Apply click-through + non-activating + toolwindow extended styles
    ex_style = user32.GetWindowLongW(h, GWL_EXSTYLE)
    new_ex = (ex_style | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW
    user32.SetWindowLongW(h, GWL_EXSTYLE, new_ex)

    if workerw and is_window_valid(workerw):
        # Convert screen (x, y) to WorkerW client coordinates for multi-monitor accuracy
        pt = wintypes.POINT(x, y)
        user32.ScreenToClient(wintypes.HWND(workerw), ctypes.byref(pt))

        # IMPORTANT: Do NOT mutate GWL_STYLE (WS_POPUP -> WS_CHILD) on a WinForms Form;
        # WinForms throws inside WndProc when a TopLevel Form has WS_CHILD toggled.
        # SetParent(hwnd, workerw) works cleanly while preserving native WS_POPUP.
        prev = user32.SetParent(h, wintypes.HWND(workerw))
        if prev or get_parent_hwnd(hwnd) == workerw:
            # Place at HWND_TOP *within* WorkerW so we render above Wallpaper Engine / wallpaper,
            # while WorkerW itself remains strictly behind SHELLDLL_DefView (desktop icons).
            user32.SetWindowPos(
                h,
                wintypes.HWND(HWND_TOP),
                int(pt.x),
                int(pt.y),
                w,
                h_px,
                SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW,
            )
            apply_windows11_acrylic(hwnd, backdrop_mode=backdrop_mode, dark_mode=dark_mode)
            return True, workerw, layout

    # Graceful fallback if WorkerW could not be acquired (e.g. non-interactive or custom shell)
    user32.SetWindowPos(
        h,
        wintypes.HWND(HWND_BOTTOM),
        x,
        y,
        w,
        h_px,
        SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW,
    )
    apply_windows11_acrylic(hwnd, backdrop_mode=backdrop_mode, dark_mode=dark_mode)
    return False, 0, f"fallback_bottom:{layout}"


def detach_from_desktop_mode(
    hwnd: int,
    screen_rect: tuple[int, int, int, int],
    *,
    prev_parent: int = 0,
    backdrop_mode: str = "clear",
    dark_mode: bool = True,
    bring_front: bool = True,
) -> None:
    """Restore widget from Desktop Mode back to interactive floating Widget Mode."""
    if sys.platform != "win32" or not hwnd:
        return

    user32 = _user32()
    h = wintypes.HWND(hwnd)
    x, y, w, h_px = (int(screen_rect[0]), int(screen_rect[1]), int(screen_rect[2]), int(screen_rect[3]))

    if get_parent_hwnd(hwnd) != 0:
        user32.SetParent(h, wintypes.HWND(0))

    ex_style = user32.GetWindowLongW(h, GWL_EXSTYLE)
    new_ex = (ex_style | WS_EX_TOOLWINDOW) & ~(WS_EX_APPWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)
    user32.SetWindowLongW(h, GWL_EXSTYLE, new_ex)

    z_target = HWND_TOP if bring_front else HWND_BOTTOM
    flags = SWP_FRAMECHANGED | SWP_SHOWWINDOW
    if not bring_front:
        flags |= SWP_NOACTIVATE

    user32.SetWindowPos(h, wintypes.HWND(z_target), x, y, w, h_px, flags)
    apply_windows11_acrylic(hwnd, backdrop_mode=backdrop_mode, dark_mode=dark_mode)

    if prev_parent and is_window_valid(prev_parent):
        user32.InvalidateRect(wintypes.HWND(prev_parent), None, True)


def cleanup_desktop_window(hwnd: int, prev_parent: int = 0) -> None:
    """Safely detach from WorkerW and repaint desktop before widget shutdown."""
    if sys.platform != "win32":
        return
    user32 = _user32()
    if hwnd and is_window_valid(hwnd) and get_parent_hwnd(hwnd) != 0:
        user32.SetParent(wintypes.HWND(hwnd), wintypes.HWND(0))
    if prev_parent and is_window_valid(prev_parent):
        user32.InvalidateRect(wintypes.HWND(prev_parent), None, True)


# =========================================================
# Desktop Empty-Space Click Detection (Protects Icons & Apps)
# =========================================================
WH_MOUSE_LL = 14
WM_LBUTTONDOWN = 0x0201
WM_LBUTTONUP = 0x0202
WM_QUIT = 0x0012
LVM_HITTEST = 0x1012
PROCESS_VM_OPERATION = 0x0008
PROCESS_VM_READ = 0x0010
PROCESS_VM_WRITE = 0x0020
MEM_COMMIT = 0x1000
MEM_RESERVE = 0x2000
MEM_RELEASE = 0x8000
PAGE_READWRITE = 0x04


class _MSLLHOOKSTRUCT(ctypes.Structure):
    _fields_ = [
        ("pt", wintypes.POINT),
        ("mouseData", wintypes.DWORD),
        ("flags", wintypes.DWORD),
        ("time", wintypes.DWORD),
        ("dwExtraInfo", ctypes.c_size_t),
    ]


class _LVHITTESTINFO(ctypes.Structure):
    _fields_ = [
        ("pt", wintypes.POINT),
        ("flags", wintypes.UINT),
        ("iItem", ctypes.c_int),
        ("iSubItem", ctypes.c_int),
        ("iGroup", ctypes.c_int),
    ]


def _get_class_name(hwnd: int) -> str:
    if not hwnd:
        return ""
    buf = ctypes.create_unicode_buffer(128)
    _user32().GetClassNameW(wintypes.HWND(hwnd), buf, 128)
    return buf.value


def is_empty_desktop_at(screen_x: int, screen_y: int) -> bool:
    """Return True iff (screen_x, screen_y) hits the Windows desktop with NO icon underneath.

    Returns False over any normal application, taskbar, Rainmeter widget, or desktop icon.
    """
    if sys.platform != "win32":
        return False

    user32 = _user32()
    kernel32 = ctypes.windll.kernel32

    pt = wintypes.POINT(int(screen_x), int(screen_y))
    hit_hwnd = int(user32.WindowFromPoint(pt) or 0)
    if not hit_hwnd:
        return False

    cls = _get_class_name(hit_hwnd)
    if cls not in ("SysListView32", "SHELLDLL_DefView", "WorkerW", "Progman"):
        return False

    if cls != "SysListView32":
        return True

    # Verify it's actually the desktop SysListView32 (parent is SHELLDLL_DefView)
    parent_cls = _get_class_name(get_parent_hwnd(hit_hwnd))
    if parent_cls != "SHELLDLL_DefView":
        return False

    # Run LVM_HITTEST inside explorer.exe to check whether a desktop icon is under the cursor
    pid = wintypes.DWORD(0)
    user32.GetWindowThreadProcessId(wintypes.HWND(hit_hwnd), ctypes.byref(pid))
    if not pid.value:
        return True

    client_pt = wintypes.POINT(int(screen_x), int(screen_y))
    user32.ScreenToClient(wintypes.HWND(hit_hwnd), ctypes.byref(client_pt))
    info = _LVHITTESTINFO(pt=client_pt, flags=0, iItem=-1, iSubItem=0, iGroup=0)

    h_proc = kernel32.OpenProcess(
        PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE,
        False,
        pid.value,
    )
    if not h_proc:
        return True

    remote_mem = None
    try:
        kernel32.VirtualAllocEx.restype = ctypes.c_void_p
        kernel32.VirtualAllocEx.argtypes = [
            wintypes.HANDLE,
            ctypes.c_void_p,
            ctypes.c_size_t,
            wintypes.DWORD,
            wintypes.DWORD,
        ]
        remote_mem = kernel32.VirtualAllocEx(
            h_proc, None, ctypes.sizeof(info), MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE
        )
        if not remote_mem:
            return True

        written = ctypes.c_size_t(0)
        kernel32.WriteProcessMemory.argtypes = [
            wintypes.HANDLE,
            ctypes.c_void_p,
            ctypes.c_void_p,
            ctypes.c_size_t,
            ctypes.POINTER(ctypes.c_size_t),
        ]
        kernel32.WriteProcessMemory(
            h_proc, remote_mem, ctypes.byref(info), ctypes.sizeof(info), ctypes.byref(written)
        )

        user32.SendMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, ctypes.c_void_p]
        user32.SendMessageW.restype = ctypes.c_ssize_t
        hit_index = int(user32.SendMessageW(wintypes.HWND(hit_hwnd), LVM_HITTEST, 0, remote_mem))
        return hit_index < 0
    except Exception:
        return True
    finally:
        if remote_mem:
            kernel32.VirtualFreeEx.argtypes = [
                wintypes.HANDLE,
                ctypes.c_void_p,
                ctypes.c_size_t,
                wintypes.DWORD,
            ]
            kernel32.VirtualFreeEx(h_proc, remote_mem, 0, MEM_RELEASE)
        kernel32.CloseHandle(h_proc)


class DesktopClickWatcher:
    """Lightweight WH_MOUSE_LL listener that detects left-clicks on empty desktop calendar area."""

    def __init__(self, on_click_cb) -> None:
        self._on_click_cb = on_click_cb
        self._thread = None
        self._thread_id: int = 0
        self._hook = None
        self._stop_requested: bool = False
        self._down_pt: tuple[int, int] | None = None

    def start(self) -> None:
        if sys.platform != "win32" or self._thread is not None:
            return
        import threading

        self._stop_requested = False
        self._thread = threading.Thread(target=self._run, name="dcg-desktop-click-hook", daemon=True)
        self._thread.start()

    def stop(self) -> None:
        self._stop_requested = True
        if sys.platform == "win32" and self._thread_id:
            try:
                _user32().PostThreadMessageW(self._thread_id, WM_QUIT, 0, 0)
            except Exception:
                pass
        self._thread = None

    def _run(self) -> None:
        user32 = _user32()
        kernel32 = ctypes.windll.kernel32
        self._thread_id = int(kernel32.GetCurrentThreadId())

        HOOKPROC = ctypes.WINFUNCTYPE(
            ctypes.c_ssize_t, ctypes.c_int, wintypes.WPARAM, ctypes.c_void_p
        )
        user32.CallNextHookEx.argtypes = [
            wintypes.HHOOK,
            ctypes.c_int,
            wintypes.WPARAM,
            ctypes.c_void_p,
        ]
        user32.CallNextHookEx.restype = ctypes.c_ssize_t
        user32.SetWindowsHookExW.argtypes = [
            ctypes.c_int,
            HOOKPROC,
            wintypes.HINSTANCE,
            wintypes.DWORD,
        ]
        user32.SetWindowsHookExW.restype = wintypes.HHOOK

        def _proc(n_code: int, w_param: int, l_param: int) -> int:
            if n_code >= 0 and (w_param == WM_LBUTTONDOWN or w_param == WM_LBUTTONUP):
                data = ctypes.cast(l_param, ctypes.POINTER(_MSLLHOOKSTRUCT)).contents
                x, y = int(data.pt.x), int(data.pt.y)
                if w_param == WM_LBUTTONDOWN:
                    self._down_pt = (x, y)
                elif w_param == WM_LBUTTONUP and self._down_pt is not None:
                    dx = abs(x - self._down_pt[0])
                    dy = abs(y - self._down_pt[1])
                    self._down_pt = None
                    if dx <= 6 and dy <= 6:
                        try:
                            self._on_click_cb(x, y)
                        except Exception:
                            pass
            return user32.CallNextHookEx(self._hook, n_code, w_param, l_param)

        cb = HOOKPROC(_proc)
        self._hook = user32.SetWindowsHookExW(WH_MOUSE_LL, cb, 0, 0)
        if not self._hook:
            return

        msg = wintypes.MSG()
        try:
            while not self._stop_requested and user32.GetMessageW(ctypes.byref(msg), 0, 0, 0) > 0:
                user32.TranslateMessage(ctypes.byref(msg))
                user32.DispatchMessageW(ctypes.byref(msg))
        finally:
            if self._hook:
                user32.UnhookWindowsHookEx(self._hook)
                self._hook = None
