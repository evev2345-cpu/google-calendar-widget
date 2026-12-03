from __future__ import annotations

import asyncio
from types import SimpleNamespace

from googleapiclient.errors import HttpError

from app.config import Settings
from app.db import CacheDB
from app.google_auth import ReauthRequiredError
from app.sync_service import SyncService


class FakeAuthManager:
    def __init__(self, *, authenticated: bool = True, raise_reauth: bool = False) -> None:
        self.authenticated = authenticated
        self.raise_reauth = raise_reauth

    def is_authenticated(self) -> bool:
        return self.authenticated

    def is_client_secret_configured(self) -> bool:
        return True

    def get_valid_credentials(self):
        if self.raise_reauth:
            raise ReauthRequiredError("Token revoked (invalid_grant)")
        return object()


class FakeCalendarClient:
    def __init__(self, *, error: Exception | None = None) -> None:
        self.error = error
        self.calls = 0

    def list_calendars(self):
        self.calls += 1
        if self.error:
            raise self.error
        return [
            {
                "id": "work",
                "summary": "업무",
                "background_color": "#3b82f6",
                "foreground_color": "#ffffff",
                "is_primary": True,
                "selected": 1,
            },
            {
                "id": "personal",
                "summary": "개인",
                "background_color": "#8b5cf6",
                "foreground_color": "#ffffff",
                "is_primary": False,
                "selected": 1,
            },
        ]

    def get_event_colors(self):
        return {"1": "#7986cb"}

    def list_events(self, calendar_id: str, time_min_iso: str, time_max_iso: str):
        if calendar_id == "work":
            return [
                {
                    "id": "w1",
                    "status": "confirmed",
                    "summary": "주간 회의",
                    "start": {"dateTime": "2026-12-04T10:00:00+09:00"},
                    "end": {"dateTime": "2026-12-04T11:00:00+09:00"},
                }
            ]
        return [
            {
                "id": "p1",
                "status": "confirmed",
                "summary": "가족 식사",
                "start": {"date": "2026-12-05"},
                "end": {"date": "2026-12-06"},
            }
        ]


def _make_http_error(status: int, headers: dict | None = None) -> HttpError:
    resp = SimpleNamespace(status=status, reason="Error", **(headers or {}))
    # HttpError accesses resp.get('retry-after') via dict-like or attributes; provide dict subclass
    class _Resp(dict):
        def __init__(self, st, hdrs):
            super().__init__(hdrs or {})
            self.status = st
            self.reason = "Error"

    return HttpError(resp=_Resp(status, headers), content=b'{"error":"simulated"}')


def _make_settings(tmp_path) -> Settings:
    return Settings(
        data_dir=tmp_path / "data",
        log_dir=tmp_path / "logs",
        client_secret_path=tmp_path / "data" / "client_secret.json",
    )


def test_sync_populates_cache_and_preserves_on_network_error(tmp_path):
    settings = _make_settings(tmp_path)
    db = CacheDB(settings.db_path)
    auth = FakeAuthManager(authenticated=True)

    good_client = FakeCalendarClient()
    svc = SyncService(settings, db, auth, client_factory=lambda _c: good_client)
    state = asyncio.run(svc.sync_month(2026, 12, force=True))
    assert state["status"] == "connected"

    view = asyncio.run(svc.get_month_view(2026, 12))
    assert len(view["events"]) == 2
    assert view["sync_status"]["from_cache"] is False

    # Simulate network failure -> cache must stay intact
    failing_client = FakeCalendarClient(error=OSError("Network unreachable"))
    svc_fail = SyncService(settings, db, auth, client_factory=lambda _c: failing_client)
    fail_state = asyncio.run(svc_fail.sync_month(2026, 12, force=True))
    assert fail_state["status"] == "offline_cache"

    cached_view = asyncio.run(svc_fail.get_month_view(2026, 12))
    assert len(cached_view["events"]) == 2
    assert cached_view["sync_status"]["status"] == "offline_cache"
    assert cached_view["sync_status"]["from_cache"] is True


def test_sync_handles_reauth_and_rate_limit_backoff(tmp_path):
    settings = _make_settings(tmp_path)
    db = CacheDB(settings.db_path)
    auth = FakeAuthManager(authenticated=True)

    svc = SyncService(settings, db, auth, client_factory=lambda _c: FakeCalendarClient())
    asyncio.run(svc.sync_month(2026, 12, force=True))

    # 429 rate limit sets backoff and preserves cache
    rate_client = FakeCalendarClient(error=_make_http_error(429, {"retry-after": "120"}))
    svc_rate = SyncService(settings, db, auth, client_factory=lambda _c: rate_client)
    rate_state = asyncio.run(svc_rate.sync_month(2026, 12, force=True))
    assert rate_state["status"] == "rate_limited"
    assert rate_state["backoff_until"] is not None

    # Non-forced call skips calling API during backoff
    asyncio.run(svc_rate.sync_month(2026, 12, force=False))
    assert rate_client.calls == 1

    # ReauthRequiredError sets reauth_required while keeping events
    auth_reauth = FakeAuthManager(authenticated=True, raise_reauth=True)
    svc_reauth = SyncService(settings, db, auth_reauth, client_factory=lambda _c: FakeCalendarClient())
    reauth_state = asyncio.run(svc_reauth.sync_month(2026, 12, force=True))
    assert reauth_state["status"] == "reauth_required"

    view = asyncio.run(svc_reauth.get_month_view(2026, 12))
    assert len(view["events"]) == 2
    assert view["sync_status"]["status"] == "reauth_required"


def test_multi_account_sync_and_individual_logout(tmp_path):
    from app.token_store import TokenStore

    settings = _make_settings(tmp_path)
    db = CacheDB(settings.db_path)
    store = TokenStore(settings.token_path)
    store.save_account("alice@gmail.com", {"token": "t-alice", "refresh_token": "r-alice"})
    store.save_account("bob@work.com", {"token": "t-bob", "refresh_token": "r-bob"})

    class MultiFakeAuth:
        def is_authenticated(self):
            return len(store.load_accounts()) > 0

        def is_client_secret_configured(self):
            return True

        def list_accounts(self):
            return [{"account_id": aid, "has_refresh_token": True} for aid in store.list_account_ids()]

        def get_valid_credentials(self, account_id=None):
            return account_id

        def logout(self, account_id=None):
            if account_id:
                store.delete_account(account_id)
            else:
                store.delete_token()

    class PerAccountClient:
        def __init__(self, account_id: str) -> None:
            self.account_id = account_id

        def list_calendars(self):
            return [
                {
                    "id": "primary",
                    "summary": self.account_id,
                    "background_color": "#3b82f6" if "alice" in self.account_id else "#10b981",
                    "foreground_color": "#ffffff",
                    "is_primary": True,
                    "selected": 1,
                }
            ]

        def get_event_colors(self):
            return {}

        def list_events(self, calendar_id: str, time_min_iso: str, time_max_iso: str):
            return [
                {
                    "id": f"evt-{self.account_id}",
                    "status": "confirmed",
                    "summary": f"{self.account_id} 회의",
                    "start": {"dateTime": "2026-12-04T10:00:00+09:00"},
                    "end": {"dateTime": "2026-12-04T11:00:00+09:00"},
                }
            ]

    auth = MultiFakeAuth()
    svc = SyncService(settings, db, auth, client_factory=lambda acc: PerAccountClient(acc))
    state = asyncio.run(svc.sync_month(2026, 12, force=True))
    assert state["status"] == "connected"

    view = asyncio.run(svc.get_month_view(2026, 12))
    titles = {e["title"] for e in view["events"]}
    assert titles == {"alice@gmail.com 회의", "bob@work.com 회의"}

    # Disconnect only bob@work.com -> alice@gmail.com stays intact
    auth.logout("bob@work.com")
    db.delete_account_data("bob@work.com")
    asyncio.run(svc.sync_month(2026, 12, force=True))

    view_after = asyncio.run(svc.get_month_view(2026, 12))
    assert [e["title"] for e in view_after["events"]] == ["alice@gmail.com 회의"]
    assert store.list_account_ids() == ["alice@gmail.com"]
