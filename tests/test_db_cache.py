from __future__ import annotations

from datetime import date
import sqlite3

from app.db import CacheDB
from app.token_store import TokenStore


def test_sqlite_wal_and_calendar_selection_preserved(tmp_path):
    db_path = tmp_path / "cache.db"
    db = CacheDB(db_path)

    with sqlite3.connect(db_path) as conn:
        mode = conn.execute("PRAGMA journal_mode;").fetchone()[0]
    assert mode.lower() == "wal"

    db.upsert_calendars(
        [
            {"id": "cal-1", "summary": "업무", "background_color": "#3b82f6", "is_primary": True},
            {"id": "cal-2", "summary": "개인", "background_color": "#8b5cf6", "is_primary": False},
        ]
    )
    db.set_calendar_selections(["cal-1"])

    # Subsequent sync updates metadata without clobbering selection preference
    db.upsert_calendars(
        [
            {"id": "cal-1", "summary": "업무(수정)", "background_color": "#2563eb", "is_primary": True},
            {"id": "cal-2", "summary": "개인", "background_color": "#8b5cf6", "is_primary": False},
        ]
    )
    selected = db.list_calendars(selected_only=True)
    assert [c["id"] for c in selected] == ["cal-1"]
    assert selected[0]["summary"] == "업무(수정)"


def test_replace_events_scoped_by_range(tmp_path):
    db = CacheDB(tmp_path / "cache.db")
    db.upsert_calendars([{"id": "cal-1", "summary": "업무", "background_color": "#3b82f6", "is_primary": True}])

    nov_evt = {
        "id": "nov-1",
        "calendar_id": "cal-1",
        "instance_date": "2026-11-15",
        "title": "11월 일정",
        "start_time": "10:00",
        "end_time": "11:00",
        "start_iso": "2026-11-15T10:00:00+09:00",
        "end_iso": "2026-11-15T11:00:00+09:00",
        "is_all_day": False,
        "is_multi_day": False,
        "color": "#3b82f6",
    }
    dec_evt = {
        "id": "dec-1",
        "calendar_id": "cal-1",
        "instance_date": "2026-12-04",
        "title": "12월 일정",
        "start_time": "14:00",
        "end_time": "15:00",
        "start_iso": "2026-12-04T14:00:00+09:00",
        "end_iso": "2026-12-04T15:00:00+09:00",
        "is_all_day": False,
        "is_multi_day": False,
        "color": "#3b82f6",
    }

    db.replace_events_in_range(date(2026, 11, 1), date(2026, 11, 30), ["cal-1"], [nov_evt])
    db.replace_events_in_range(date(2026, 12, 1), date(2026, 12, 31), ["cal-1"], [dec_evt])

    # Replace December with empty list -> November remains intact
    db.replace_events_in_range(date(2026, 12, 1), date(2026, 12, 31), ["cal-1"], [])
    nov_rows = db.get_events_in_range(date(2026, 11, 1), date(2026, 11, 30))
    dec_rows = db.get_events_in_range(date(2026, 12, 1), date(2026, 12, 31))
    assert len(nov_rows) == 1
    assert dec_rows == []


def test_token_store_dpapi_roundtrip(tmp_path):
    token_path = tmp_path / "token.dpapi"
    store = TokenStore(token_path)
    secret_payload = {
        "token": "ya29.super-secret-access-token",
        "refresh_token": "1//super-secret-refresh-token",
        "client_id": "test-client-id",
        "client_secret": "test-client-secret",
    }
    store.save_token(secret_payload)
    assert store.has_token() is True

    raw_bytes = token_path.read_bytes()
    assert b"super-secret-refresh-token" not in raw_bytes
    assert b"super-secret-access-token" not in raw_bytes

    loaded = store.load_token()
    assert loaded == secret_payload

    store.delete_token()
    assert store.has_token() is False
    assert store.load_token() is None
