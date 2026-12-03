"""Local OAuth token persistence encrypted via Windows DPAPI (CryptProtectData)."""

from __future__ import annotations

import ctypes
from ctypes import wintypes
import json
import os
import sys
from pathlib import Path
from typing import Any

CRYPTPROTECT_UI_FORBIDDEN = 0x1


class _DATA_BLOB(ctypes.Structure):
    _fields_ = [
        ("cbData", wintypes.DWORD),
        ("pbData", ctypes.POINTER(ctypes.c_ubyte)),
    ]


def _dpapi_protect(plaintext: bytes) -> bytes:
    crypt32 = ctypes.windll.crypt32
    kernel32 = ctypes.windll.kernel32
    kernel32.LocalFree.argtypes = [ctypes.c_void_p]
    kernel32.LocalFree.restype = ctypes.c_void_p

    buf = ctypes.create_string_buffer(plaintext, len(plaintext))
    blob_in = _DATA_BLOB(
        len(plaintext),
        ctypes.cast(buf, ctypes.POINTER(ctypes.c_ubyte)),
    )
    blob_out = _DATA_BLOB()

    ok = crypt32.CryptProtectData(
        ctypes.byref(blob_in),
        "DesktopCalendarGlassToken",
        None,
        None,
        None,
        CRYPTPROTECT_UI_FORBIDDEN,
        ctypes.byref(blob_out),
    )
    if not ok:
        raise ctypes.WinError()

    try:
        return ctypes.string_at(blob_out.pbData, blob_out.cbData)
    finally:
        kernel32.LocalFree(ctypes.cast(blob_out.pbData, ctypes.c_void_p))


def _dpapi_unprotect(ciphertext: bytes) -> bytes:
    crypt32 = ctypes.windll.crypt32
    kernel32 = ctypes.windll.kernel32
    kernel32.LocalFree.argtypes = [ctypes.c_void_p]
    kernel32.LocalFree.restype = ctypes.c_void_p

    buf = ctypes.create_string_buffer(ciphertext, len(ciphertext))
    blob_in = _DATA_BLOB(
        len(ciphertext),
        ctypes.cast(buf, ctypes.POINTER(ctypes.c_ubyte)),
    )
    blob_out = _DATA_BLOB()

    ok = crypt32.CryptUnprotectData(
        ctypes.byref(blob_in),
        None,
        None,
        None,
        None,
        CRYPTPROTECT_UI_FORBIDDEN,
        ctypes.byref(blob_out),
    )
    if not ok:
        raise ctypes.WinError()

    try:
        return ctypes.string_at(blob_out.pbData, blob_out.cbData)
    finally:
        kernel32.LocalFree(ctypes.cast(blob_out.pbData, ctypes.c_void_p))


class TokenStore:
    """Persist Google OAuth credentials securely on the local machine."""

    def __init__(self, token_path: Path) -> None:
        self.token_path = token_path

    def has_token(self) -> bool:
        return self.token_path.is_file() and self.token_path.stat().st_size > 0

    def save_token(self, token_data: dict[str, Any]) -> None:
        self.token_path.parent.mkdir(parents=True, exist_ok=True)
        payload = json.dumps(token_data, ensure_ascii=False).encode("utf-8")
        if sys.platform == "win32":
            stored = _dpapi_protect(payload)
        else:
            stored = payload

        tmp_path = self.token_path.with_suffix(".tmp")
        tmp_path.write_bytes(stored)
        if sys.platform != "win32":
            os.chmod(tmp_path, 0o600)
        tmp_path.replace(self.token_path)

    def load_token(self) -> dict[str, Any] | None:
        if not self.has_token():
            return None
        try:
            raw = self.token_path.read_bytes()
            decrypted = _dpapi_unprotect(raw) if sys.platform == "win32" else raw
            data = json.loads(decrypted.decode("utf-8"))
            if isinstance(data, dict):
                return data
        except Exception:
            return None
        return None

    def delete_token(self) -> None:
        if self.token_path.exists():
            self.token_path.unlink()

    # Multi-account storage helpers (stored inside the same DPAPI-encrypted file)
    def load_accounts(self) -> dict[str, dict[str, Any]]:
        data = self.load_token()
        if not data:
            return {}
        if isinstance(data.get("accounts"), dict):
            return {
                str(k): v
                for k, v in data["accounts"].items()
                if isinstance(v, dict) and (v.get("refresh_token") or v.get("token"))
            }
        if data.get("refresh_token") or data.get("token"):
            return {"default": data}
        return {}

    def save_account(self, account_id: str, token_data: dict[str, Any]) -> None:
        accounts = self.load_accounts()
        accounts[account_id] = token_data
        self.save_token({"version": 2, "accounts": accounts})

    def rename_account(self, old_id: str, new_id: str) -> None:
        if old_id == new_id:
            return
        accounts = self.load_accounts()
        if old_id not in accounts:
            return
        token_data = accounts.pop(old_id)
        accounts[new_id] = token_data
        self.save_token({"version": 2, "accounts": accounts})

    def delete_account(self, account_id: str) -> None:
        accounts = self.load_accounts()
        if account_id in accounts:
            del accounts[account_id]
        if not accounts:
            self.delete_token()
        else:
            self.save_token({"version": 2, "accounts": accounts})

    def list_account_ids(self) -> list[str]:
        return list(self.load_accounts().keys())
