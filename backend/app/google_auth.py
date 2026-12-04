"""Google OAuth 2.0 (Authorization Code + PKCE) multi-account manager for 127.0.0.1 backend."""

from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import secrets
from typing import Any

from google.auth.exceptions import RefreshError
from google.auth.transport.requests import Request as GoogleAuthRequest
from google.oauth2.credentials import Credentials
from google_auth_oauthlib.flow import Flow

from app.config import Settings
from app.google_calendar import GoogleCalendarClient
from app.token_store import TokenStore

SCOPES = [
    "https://www.googleapis.com/auth/calendar.readonly",
    "https://www.googleapis.com/auth/calendar.events",
]
STATE_TTL_MINUTES = 10


class ClientSecretMissingError(Exception):
    """Raised when data/client_secret.json is missing or invalid."""


class OAuthStateError(Exception):
    """Raised when OAuth state is unknown or expired."""


class ReauthRequiredError(Exception):
    """Raised when refresh token is missing, expired, or revoked (invalid_grant)."""


@dataclass
class _PendingAuthState:
    code_verifier: str
    expires_at: datetime


def _credentials_to_dict(creds: Credentials) -> dict[str, Any]:
    return {
        "token": creds.token,
        "refresh_token": creds.refresh_token,
        "token_uri": creds.token_uri,
        "client_id": creds.client_id,
        "client_secret": creds.client_secret,
        "scopes": list(creds.scopes or SCOPES),
        "expiry": creds.expiry.isoformat() if creds.expiry else None,
    }


def _credentials_from_dict(data: dict[str, Any]) -> Credentials:
    expiry: datetime | None = None
    raw_expiry = data.get("expiry")
    if raw_expiry:
        try:
            expiry = datetime.fromisoformat(str(raw_expiry))
            # google.oauth2.credentials.Credentials compares expiry with naive utcnow()
            if expiry.tzinfo is not None:
                expiry = expiry.astimezone(timezone.utc).replace(tzinfo=None)
        except ValueError:
            expiry = None

    return Credentials(
        token=data.get("token"),
        refresh_token=data.get("refresh_token"),
        token_uri=data.get("token_uri") or "https://oauth2.googleapis.com/token",
        client_id=data.get("client_id"),
        client_secret=data.get("client_secret"),
        scopes=data.get("scopes") or SCOPES,
        expiry=expiry,
    )


class GoogleAuthManager:
    """Handles multi-account OAuth login URL creation, token exchange, refresh, and logout."""

    def __init__(self, settings: Settings, token_store: TokenStore) -> None:
        self.settings = settings
        self.token_store = token_store
        self._pending_states: dict[str, _PendingAuthState] = {}

    def is_client_secret_configured(self) -> bool:
        path: Path = self.settings.client_secret_path
        if not path.is_file():
            return False
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
            return isinstance(data, dict) and ("installed" in data or "web" in data)
        except Exception:
            return False

    def list_accounts(self) -> list[dict[str, Any]]:
        accounts = self.token_store.load_accounts()
        return [
            {
                "account_id": aid,
                "has_refresh_token": bool(tok.get("refresh_token")),
            }
            for aid, tok in accounts.items()
        ]

    def is_authenticated(self) -> bool:
        return len(self.token_store.load_accounts()) > 0

    def _prune_expired_states(self) -> None:
        now = datetime.now(timezone.utc)
        expired = [k for k, v in self._pending_states.items() if v.expires_at <= now]
        for key in expired:
            del self._pending_states[key]

    def _build_flow(self, *, state: str | None = None, code_verifier: str | None = None) -> Flow:
        if not self.is_client_secret_configured():
            raise ClientSecretMissingError(
                f"OAuth 클라이언트 파일이 없습니다: {self.settings.client_secret_path}"
            )
        return Flow.from_client_secrets_file(
            str(self.settings.client_secret_path),
            scopes=SCOPES,
            redirect_uri=self.settings.redirect_uri,
            state=state,
            code_verifier=code_verifier,
        )

    def create_authorization_url(self) -> tuple[str, str]:
        self._prune_expired_states()
        state = secrets.token_urlsafe(24)
        flow = self._build_flow(state=state)
        auth_url, returned_state = flow.authorization_url(
            access_type="offline",
            include_granted_scopes="true",
            prompt="select_account consent",
        )
        code_verifier = flow.code_verifier or ""
        self._pending_states[returned_state] = _PendingAuthState(
            code_verifier=code_verifier,
            expires_at=datetime.now(timezone.utc) + timedelta(minutes=STATE_TTL_MINUTES),
        )
        return auth_url, returned_state

    def exchange_code(self, state: str, code: str) -> tuple[str, Credentials]:
        self._prune_expired_states()
        pending = self._pending_states.pop(state, None)
        if pending is None:
            raise OAuthStateError("유효하지 않거나 만료된 OAuth state입니다. 다시 시도해 주세요.")

        flow = self._build_flow(state=state, code_verifier=pending.code_verifier or None)
        flow.fetch_token(code=code)
        creds = flow.credentials

        email = GoogleCalendarClient(creds).get_primary_email()
        account_id = email or f"account-{secrets.token_hex(3)}"
        self.token_store.save_account(account_id, _credentials_to_dict(creds))
        return account_id, creds

    def migrate_default_account(self, new_account_id: str) -> None:
        if new_account_id and new_account_id != "default":
            self.token_store.rename_account("default", new_account_id)

    def get_valid_credentials(self, account_id: str | None = None) -> Credentials:
        accounts = self.token_store.load_accounts()
        if not accounts:
            raise ReauthRequiredError("Google 계정 인증 정보가 없습니다. 다시 로그인해 주세요.")

        target_id = account_id if account_id is not None else next(iter(accounts.keys()))
        data = accounts.get(target_id)
        if not data:
            raise ReauthRequiredError(f"계정({target_id})의 인증 정보가 없습니다.")

        creds = _credentials_from_dict(data)
        if creds.valid:
            return creds

        if not creds.refresh_token:
            raise ReauthRequiredError(f"계정({target_id})의 갱신 토큰이 없습니다. 다시 로그인해 주세요.")

        try:
            creds.refresh(GoogleAuthRequest())
        except RefreshError as exc:
            raise ReauthRequiredError(
                f"계정({target_id})의 Google 인증이 만료되었거나 취소되었습니다. 다시 로그인해 주세요."
            ) from exc

        self.token_store.save_account(target_id, _credentials_to_dict(creds))
        return creds

    def logout(self, account_id: str | None = None) -> None:
        if account_id:
            self.token_store.delete_account(account_id)
        else:
            self.token_store.delete_token()
