"""Win32 and Windows 11 DWM helpers for transparent Acrylic desktop widget."""

from __future__ import annotations

import ctypes
from ctypes import wintypes
import sys

# Window style constants
GWL_EXSTYLE = -20
WS_EX_TOOLWINDOW = 0x00000080
WS_EX_APPWINDOW = 0x00040000

# SetWindowPos constants
HWND_BOTTOM = 1
HWND_TOP = 0
SWP_NOSIZE = 0x0001
SWP_NOMOVE = 0x0002
SWP_NOZORDER = 0x0004
SWP_NOACTIVATE = 0x0010
SWP_FRAMECHANGED = 0x0020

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

    mode = (backdrop_mode or "acrylic").lower()
    if mode == "clear":
        accent_state = 0  # ACCENT_DISABLED (pure crystal-clear glass over live desktop)
        gradient_color = 0x00000000
    elif mode == "blur":
        accent_state = 3  # ACCENT_ENABLE_BLURBEHIND
        gradient_color = 0x00000000
    else:
        accent_state = 4  # ACCENT_ENABLE_ACRYLICBLURBEHIND (always-on blur when unfocused)
        gradient_color = 0x0810141C if dark_mode else 0x08F4F8FC

    try:
        user32.SetWindowCompositionAttribute.argtypes = [
            wintypes.HWND,
            ctypes.POINTER(_WINDOWCOMPOSITIONATTRIBDATA),
        ]
        user32.SetWindowCompositionAttribute.restype = wintypes.BOOL

        accent = _ACCENT_POLICY(
            AccentState=accent_state,
            AccentFlags=2 if accent_state != 0 else 0,
            GradientColor=gradient_color,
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
