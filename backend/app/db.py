"""SQLite cache database in WAL mode for calendars, normalized events, and sync state."""

from __future__ import annotations

import sqlite3
from contextlib import contextmanager
from datetime import date, datetime, timezone
from pathlib import Path
from typing import Any, Iterator


def utc_now_iso() -> str:
    return datetime.now(timezone.utc).isoformat()


class CacheDB:
    """Thread-safe SQLite helper using WAL mode and explicit transactions."""

    def __init__(self, db_path: Path) -> None:
        self.db_path = db_path
        self.db_path.parent.mkdir(parents=True, exist_ok=True)
        self._init_schema()

    @contextmanager
    def _connect(self) -> Iterator[sqlite3.Connection]:
        conn = sqlite3.connect(str(self.db_path), timeout=15.0)
        conn.row_factory = sqlite3.Row
        try:
            conn.execute("PRAGMA journal_mode=WAL;")
            conn.execute("PRAGMA foreign_keys=ON;")
            yield conn
            conn.commit()
        except Exception:
            conn.rollback()
            raise
        finally:
            conn.close()

    def _init_schema(self) -> None:
        with self._connect() as conn:
            conn.executescript(
                """
                CREATE TABLE IF NOT EXISTS calendars (
                    id TEXT PRIMARY KEY,
                    summary TEXT NOT NULL,
                    background_color TEXT NOT NULL,
                    foreground_color TEXT NOT NULL DEFAULT '#ffffff',
                    is_primary INTEGER NOT NULL DEFAULT 0,
                    selected INTEGER NOT NULL DEFAULT 1,
                    updated_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS events (
                    id TEXT NOT NULL,
                    calendar_id TEXT NOT NULL,
                    instance_date TEXT NOT NULL,
                    title TEXT NOT NULL,
                    start_time TEXT NOT NULL,
                    end_time TEXT NOT NULL,
                    start_iso TEXT NOT NULL,
                    end_iso TEXT NOT NULL,
                    is_all_day INTEGER NOT NULL DEFAULT 0,
                    is_multi_day INTEGER NOT NULL DEFAULT 0,
                    day_index INTEGER NOT NULL DEFAULT 1,
                    total_days INTEGER NOT NULL DEFAULT 1,
                    color TEXT NOT NULL,
                    location TEXT NOT NULL DEFAULT '',
                    description TEXT NOT NULL DEFAULT '',
                    updated_at TEXT NOT NULL,
                    PRIMARY KEY (calendar_id, id, instance_date),
                    FOREIGN KEY (calendar_id) REFERENCES calendars(id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS idx_events_instance_date
                    ON events(instance_date);

                CREATE TABLE IF NOT EXISTS sync_state (
                    key TEXT PRIMARY KEY,
                    status TEXT NOT NULL,
                    last_success_at TEXT,
                    last_attempt_at TEXT,
                    error_code TEXT,
                    error_message TEXT,
                    backoff_until TEXT,
                    consecutive_failures INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS month_windows (
                    window_key TEXT PRIMARY KEY,
                    synced_at TEXT NOT NULL
                );
                """
            )
            row = conn.execute(
                "SELECT key FROM sync_state WHERE key = 'global'"
            ).fetchone()
            if row is None:
                conn.execute(
                    """
                    INSERT INTO sync_state (
                        key, status, last_success_at, last_attempt_at,
                        error_code, error_message, backoff_until, consecutive_failures
                    ) VALUES ('global', 'not_authenticated', NULL, NULL, NULL, NULL, NULL, 0)
                    """
                )

            # Schema migration for multi-account calendar columns
            cols = {
                r["name"]
                for r in conn.execute("PRAGMA table_info(calendars)").fetchall()
            }
            if "account_email" not in cols:
                conn.execute(
                    "ALTER TABLE calendars ADD COLUMN account_email TEXT NOT NULL DEFAULT ''"
                )
            if "google_calendar_id" not in cols:
                conn.execute(
                    "ALTER TABLE calendars ADD COLUMN google_calendar_id TEXT NOT NULL DEFAULT ''"
                )

    def upsert_calendars(self, calendars: list[dict[str, Any]]) -> None:
        """Upsert calendars while preserving user's existing selection preference."""
        now = utc_now_iso()
        incoming_ids = [c["id"] for c in calendars]
        with self._connect() as conn:
            existing_selected = {
                row["id"]: int(row["selected"])
                for row in conn.execute("SELECT id, selected FROM calendars").fetchall()
            }
            for cal in calendars:
                cid = cal["id"]
                gcal_id = cal.get("google_calendar_id") or cid
                account_email = cal.get("account_email", "")
                selected = existing_selected.get(
                    cid,
                    existing_selected.get(gcal_id, int(cal.get("selected", 1))),
                )
                conn.execute(
                    """
                    INSERT INTO calendars (
                        id, summary, background_color, foreground_color,
                        is_primary, selected, updated_at, account_email, google_calendar_id
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
                    ON CONFLICT(id) DO UPDATE SET
                        summary = excluded.summary,
                        background_color = excluded.background_color,
                        foreground_color = excluded.foreground_color,
                        is_primary = excluded.is_primary,
                        selected = ?,
                        updated_at = excluded.updated_at,
                        account_email = excluded.account_email,
                        google_calendar_id = excluded.google_calendar_id
                    """,
                    (
                        cid,
                        cal.get("summary", "Calendar"),
                        cal.get("background_color", "#3b82f6"),
                        cal.get("foreground_color", "#ffffff"),
                        1 if cal.get("is_primary") else 0,
                        selected,
                        now,
                        account_email,
                        gcal_id,
                        selected,
                    ),
                )
            if incoming_ids:
                placeholders = ",".join("?" for _ in incoming_ids)
                conn.execute(
                    f"DELETE FROM calendars WHERE id NOT IN ({placeholders})",
                    incoming_ids,
                )
            else:
                conn.execute("DELETE FROM calendars")

    def delete_account_data(self, account_email: str) -> None:
        with self._connect() as conn:
            conn.execute(
                "DELETE FROM calendars WHERE account_email = ?",
                (account_email,),
            )
            conn.execute("DELETE FROM month_windows")

    def set_calendar_selections(self, selected_ids: list[str]) -> None:
        selected_set = set(selected_ids)
        with self._connect() as conn:
            rows = conn.execute("SELECT id FROM calendars").fetchall()
            for row in rows:
                flag = 1 if row["id"] in selected_set else 0
                conn.execute(
                    "UPDATE calendars SET selected = ? WHERE id = ?",
                    (flag, row["id"]),
                )

    def list_calendars(self, selected_only: bool = False) -> list[dict[str, Any]]:
        query = (
            "SELECT id, summary, background_color, foreground_color, "
            "is_primary, selected, updated_at, account_email, google_calendar_id FROM calendars"
        )
        if selected_only:
            query += " WHERE selected = 1"
        query += " ORDER BY account_email COLLATE NOCASE ASC, is_primary DESC, summary COLLATE NOCASE ASC"
        with self._connect() as conn:
            rows = conn.execute(query).fetchall()
            return [dict(r) for r in rows]

    def replace_events_in_range(
        self,
        range_start: date,
        range_end: date,
        calendar_ids: list[str],
        events: list[dict[str, Any]],
    ) -> None:
        """Atomically replace events within [range_start, range_end] for synced calendars."""
        now = utc_now_iso()
        start_str = range_start.isoformat()
        end_str = range_end.isoformat()

        with self._connect() as conn:
            if calendar_ids:
                placeholders = ",".join("?" for _ in calendar_ids)
                conn.execute(
                    f"""
                    DELETE FROM events
                    WHERE instance_date >= ? AND instance_date <= ?
                      AND calendar_id IN ({placeholders})
                    """,
                    [start_str, end_str, *calendar_ids],
                )
            else:
                conn.execute(
                    "DELETE FROM events WHERE instance_date >= ? AND instance_date <= ?",
                    (start_str, end_str),
                )

            if events:
                conn.executemany(
                    """
                    INSERT OR REPLACE INTO events (
                        id, calendar_id, instance_date, title,
                        start_time, end_time, start_iso, end_iso,
                        is_all_day, is_multi_day, day_index, total_days,
                        color, location, description, updated_at
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    [
                        (
                            e["id"],
                            e["calendar_id"],
                            e["instance_date"],
                            e["title"],
                            e["start_time"],
                            e["end_time"],
                            e["start_iso"],
                            e["end_iso"],
                            1 if e["is_all_day"] else 0,
                            1 if e["is_multi_day"] else 0,
                            int(e.get("day_index", 1)),
                            int(e.get("total_days", 1)),
                            e["color"],
                            e.get("location", ""),
                            e.get("description", ""),
                            now,
                        )
                        for e in events
                    ],
                )

    def get_events_in_range(
        self, range_start: date, range_end: date, selected_only: bool = True
    ) -> list[dict[str, Any]]:
        start_str = range_start.isoformat()
        end_str = range_end.isoformat()
        sql = """
            SELECT
                e.id,
                e.calendar_id,
                c.summary AS calendar_name,
                e.instance_date,
                e.title,
                e.start_time,
                e.end_time,
                e.start_iso,
                e.end_iso,
                e.is_all_day,
                e.is_multi_day,
                e.day_index,
                e.total_days,
                e.color,
                e.location
            FROM events e
            JOIN calendars c ON e.calendar_id = c.id
            WHERE e.instance_date >= ? AND e.instance_date <= ?
        """
        if selected_only:
            sql += " AND c.selected = 1"
        sql += " ORDER BY e.instance_date ASC, e.is_all_day DESC, e.start_time ASC, e.title COLLATE NOCASE ASC"

        with self._connect() as conn:
            rows = conn.execute(sql, (start_str, end_str)).fetchall()
            return [dict(r) for r in rows]

    def mark_month_synced(self, year: int, month: int) -> None:
        key = f"{year:04d}-{month:02d}"
        with self._connect() as conn:
            conn.execute(
                """
                INSERT INTO month_windows (window_key, synced_at)
                VALUES (?, ?)
                ON CONFLICT(window_key) DO UPDATE SET synced_at = excluded.synced_at
                """,
                (key, utc_now_iso()),
            )

    def is_month_synced(self, year: int, month: int) -> bool:
        key = f"{year:04d}-{month:02d}"
        with self._connect() as conn:
            row = conn.execute(
                "SELECT window_key FROM month_windows WHERE window_key = ?", (key,)
            ).fetchone()
            return row is not None

    def clear_synced_windows(self) -> None:
        with self._connect() as conn:
            conn.execute("DELETE FROM month_windows")

    def clear_all_calendar_data(self) -> None:
        with self._connect() as conn:
            conn.execute("DELETE FROM events")
            conn.execute("DELETE FROM calendars")
            conn.execute("DELETE FROM month_windows")

    def get_sync_state(self) -> dict[str, Any]:
        with self._connect() as conn:
            row = conn.execute(
                "SELECT * FROM sync_state WHERE key = 'global'"
            ).fetchone()
            return dict(row) if row else {
                "key": "global",
                "status": "not_authenticated",
                "last_success_at": None,
                "last_attempt_at": None,
                "error_code": None,
                "error_message": None,
                "backoff_until": None,
                "consecutive_failures": 0,
            }

    def update_sync_state(
        self,
        *,
        status: str,
        last_success_at: str | None = None,
        last_attempt_at: str | None = None,
        error_code: str | None = None,
        error_message: str | None = None,
        backoff_until: str | None = None,
        consecutive_failures: int | None = None,
        preserve_last_success: bool = True,
    ) -> dict[str, Any]:
        current = self.get_sync_state()
        final_success = (
            current.get("last_success_at")
            if (preserve_last_success and last_success_at is None)
            else last_success_at
        )
        final_failures = (
            current.get("consecutive_failures", 0)
            if consecutive_failures is None
            else consecutive_failures
        )
        final_attempt = last_attempt_at or utc_now_iso()

        with self._connect() as conn:
            conn.execute(
                """
                UPDATE sync_state SET
                    status = ?,
                    last_success_at = ?,
                    last_attempt_at = ?,
                    error_code = ?,
                    error_message = ?,
                    backoff_until = ?,
                    consecutive_failures = ?
                WHERE key = 'global'
                """,
                (
                    status,
                    final_success,
                    final_attempt,
                    error_code,
                    error_message,
                    backoff_until,
                    final_failures,
                ),
            )
        return self.get_sync_state()
