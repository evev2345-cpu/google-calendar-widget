"""Synchronization orchestrator with caching, rate-limit backoff, and error isolation."""

from __future__ import annotations

import asyncio
from calendar import monthrange
from datetime import date, datetime, time, timedelta, timezone
import logging
import random
from typing import Any, Callable
from zoneinfo import ZoneInfo

from google.auth.exceptions import RefreshError, TransportError
from googleapiclient.errors import HttpError

from app.config import Settings
from app.db import CacheDB, utc_now_iso
from app.event_normalizer import normalize_google_events
from app.google_auth import GoogleAuthManager, ReauthRequiredError
from app.google_calendar import GoogleCalendarClient

logger = logging.getLogger("dcg.sync")


def month_grid_bounds(year: int, month: int) -> tuple[date, date]:
    """Return the broadest 42-day grid range covering both Sunday and Monday week starts."""
    first = date(year, month, 1)
    last = date(year, month, monthrange(year, month)[1])
    return first - timedelta(days=7), last + timedelta(days=14)


def shift_year_month(year: int, month: int, delta_months: int) -> tuple[int, int]:
    idx = year * 12 + (month - 1) + delta_months
    return idx // 12, (idx % 12) + 1


def _extract_retry_after_seconds(err: HttpError) -> int | None:
    resp = getattr(err, "resp", None)
    if not resp:
        return None
    raw = resp.get("retry-after") or resp.get("Retry-After")
    if not raw:
        return None
    try:
        return max(1, int(float(raw)))
    except (TypeError, ValueError):
        return None


class SyncService:
    """Coordinates Google Calendar syncs into SQLite with fault tolerance."""

    def __init__(
        self,
        settings: Settings,
        db: CacheDB,
        auth_manager: GoogleAuthManager,
        client_factory: Callable[[Any], Any] = GoogleCalendarClient,
    ) -> None:
        self.settings = settings
        self.db = db
        self.auth_manager = auth_manager
        self.client_factory = client_factory
        self._lock = asyncio.Lock()

    def _compute_backoff_iso(self, failures: int, retry_after: int | None = None) -> str:
        if retry_after is not None:
            delay = min(3600, retry_after)
        else:
            base = min(3600, 60 * (2 ** max(0, failures - 1)))
            jitter = random.randint(0, max(5, int(base * 0.2)))
            delay = min(3600, base + jitter)
        target = datetime.now(timezone.utc) + timedelta(seconds=delay)
        return target.isoformat()

    def _sync_window_blocking(
        self,
        months: list[tuple[int, int]],
        force: bool = False,
    ) -> dict[str, Any]:
        state = self.db.get_sync_state()

        if not self.auth_manager.is_authenticated():
            return self.db.update_sync_state(
                status="not_authenticated",
                error_code=None,
                error_message="Google 계정이 연결되지 않았습니다.",
                backoff_until=None,
                consecutive_failures=0,
            )

        if not force and state.get("backoff_until"):
            try:
                until_dt = datetime.fromisoformat(state["backoff_until"])
                if until_dt > datetime.now(timezone.utc):
                    logger.info("Skipping sync due to active backoff until %s", until_dt.isoformat())
                    return state
            except ValueError:
                pass

        # Determine unified date span covering all requested months
        bounds = [month_grid_bounds(y, m) for y, m in months]
        range_start = min(b[0] for b in bounds)
        range_end = max(b[1] for b in bounds)

        local_tz = ZoneInfo(self.settings.timezone)
        time_min = datetime.combine(range_start - timedelta(days=1), time.min, tzinfo=local_tz).isoformat()
        time_max = datetime.combine(range_end + timedelta(days=1), time.max, tzinfo=local_tz).isoformat()

        try:
            if hasattr(self.auth_manager, "list_accounts"):
                account_entries = self.auth_manager.list_accounts()
                account_clients: list[tuple[str, Any, list[dict[str, Any]]]] = []
                all_calendars: list[dict[str, Any]] = []

                for entry in account_entries:
                    account_id = entry["account_id"]
                    creds = self.auth_manager.get_valid_credentials(account_id)
                    client = self.client_factory(creds)
                    raw_cals = client.list_calendars()

                    # Automatically upgrade legacy "default" label to primary email
                    if account_id == "default":
                        primary = next((c for c in raw_cals if c.get("is_primary")), None)
                        if primary and primary.get("id"):
                            resolved_email = str(primary["id"])
                            if hasattr(self.auth_manager, "migrate_default_account"):
                                self.auth_manager.migrate_default_account(resolved_email)
                            account_id = resolved_email

                    scoped_cals: list[dict[str, Any]] = []
                    for c in raw_cals:
                        raw_cid = str(c["id"])
                        scoped = dict(c)
                        scoped["id"] = f"{account_id}::{raw_cid}"
                        scoped["google_calendar_id"] = raw_cid
                        scoped["account_email"] = account_id
                        scoped_cals.append(scoped)

                    all_calendars.extend(scoped_cals)
                    account_clients.append((account_id, client, scoped_cals))

                self.db.upsert_calendars(all_calendars)
                selected_ids = {
                    c["id"] for c in self.db.list_calendars(selected_only=True)
                }

                normalized_all: list[dict[str, Any]] = []
                synced_cal_ids: list[str] = []
                for _account_id, client, scoped_cals in account_clients:
                    event_colors = client.get_event_colors()
                    for cal in scoped_cals:
                        if cal["id"] not in selected_ids:
                            continue
                        synced_cal_ids.append(cal["id"])
                        raw_events = client.list_events(
                            cal["google_calendar_id"], time_min, time_max
                        )
                        normalized_all.extend(
                            normalize_google_events(
                                raw_events,
                                calendar_id=cal["id"],
                                calendar_color=cal["background_color"],
                                event_colors=event_colors,
                                tz_name=self.settings.timezone,
                                range_start=range_start,
                                range_end=range_end,
                            )
                        )
            else:
                creds = self.auth_manager.get_valid_credentials()
                client = self.client_factory(creds)
                calendars = client.list_calendars()
                self.db.upsert_calendars(calendars)

                selected_calendars = self.db.list_calendars(selected_only=True)
                event_colors = client.get_event_colors()

                normalized_all = []
                synced_cal_ids = []
                for cal in selected_calendars:
                    cid = cal["id"]
                    synced_cal_ids.append(cid)
                    raw_events = client.list_events(cid, time_min, time_max)
                    normalized_all.extend(
                        normalize_google_events(
                            raw_events,
                            calendar_id=cid,
                            calendar_color=cal["background_color"],
                            event_colors=event_colors,
                            tz_name=self.settings.timezone,
                            range_start=range_start,
                            range_end=range_end,
                        )
                    )

            self.db.replace_events_in_range(
                range_start,
                range_end,
                synced_cal_ids,
                normalized_all,
            )
            for y, m in months:
                self.db.mark_month_synced(y, m)

            now_iso = utc_now_iso()
            return self.db.update_sync_state(
                status="connected",
                last_success_at=now_iso,
                last_attempt_at=now_iso,
                error_code=None,
                error_message=None,
                backoff_until=None,
                consecutive_failures=0,
                preserve_last_success=False,
            )

        except ReauthRequiredError as exc:
            logger.warning("Google OAuth re-authentication required: %s", exc)
            return self.db.update_sync_state(
                status="reauth_required",
                error_code="invalid_grant",
                error_message=str(exc),
                backoff_until=None,
                consecutive_failures=state.get("consecutive_failures", 0) + 1,
            )
        except HttpError as exc:
            http_status = getattr(getattr(exc, "resp", None), "status", None)
            failures = state.get("consecutive_failures", 0) + 1
            if http_status == 401:
                logger.warning("Google API returned 401 Unauthorized.")
                return self.db.update_sync_state(
                    status="reauth_required",
                    error_code="http_401",
                    error_message="인증 토큰이 만료되었거나 취소되었습니다. 다시 로그인해 주세요.",
                    backoff_until=None,
                    consecutive_failures=failures,
                )
            if http_status in (403, 429) or (http_status is not None and http_status >= 500):
                retry_after = _extract_retry_after_seconds(exc)
                backoff_until = self._compute_backoff_iso(failures, retry_after)
                logger.warning(
                    "Google API throttled/unavailable (%s). Backoff until %s",
                    http_status,
                    backoff_until,
                )
                return self.db.update_sync_state(
                    status="rate_limited" if http_status in (403, 429) else "error",
                    error_code=f"http_{http_status}",
                    error_message=f"Google API 일시 제한({http_status}) · 캐시 표시 중",
                    backoff_until=backoff_until,
                    consecutive_failures=failures,
                )
            logger.exception("Unexpected Google API HttpError")
            return self.db.update_sync_state(
                status="error",
                error_code=f"http_{http_status or 'unknown'}",
                error_message="Google Calendar API 오류 · 마지막 캐시 표시 중",
                backoff_until=self._compute_backoff_iso(failures),
                consecutive_failures=failures,
            )
        except (RefreshError, TransportError, OSError, TimeoutError) as exc:
            failures = state.get("consecutive_failures", 0) + 1
            logger.warning("Network/transport error during sync: %s", exc)
            return self.db.update_sync_state(
                status="offline_cache",
                error_code="network_error",
                error_message="네트워크 오류 · 마지막 저장된 일정 표시 중",
                backoff_until=self._compute_backoff_iso(min(failures, 4)),
                consecutive_failures=failures,
            )
        except Exception as exc:
            failures = state.get("consecutive_failures", 0) + 1
            logger.exception("Unexpected sync error: %s", exc)
            return self.db.update_sync_state(
                status="error",
                error_code="unexpected_error",
                error_message="동기화 오류 · 마지막 저장된 일정 표시 중",
                backoff_until=self._compute_backoff_iso(failures),
                consecutive_failures=failures,
            )

    async def sync_current_window(self, force: bool = False) -> dict[str, Any]:
        today = datetime.now(ZoneInfo(self.settings.timezone)).date()
        prev_y, prev_m = shift_year_month(today.year, today.month, -1)
        next_y, next_m = shift_year_month(today.year, today.month, 1)
        months = [(prev_y, prev_m), (today.year, today.month), (next_y, next_m)]
        async with self._lock:
            return await asyncio.to_thread(self._sync_window_blocking, months, force)

    async def sync_month(self, year: int, month: int, force: bool = False) -> dict[str, Any]:
        async with self._lock:
            return await asyncio.to_thread(self._sync_window_blocking, [(year, month)], force)

    async def get_month_view(self, year: int, month: int) -> dict[str, Any]:
        authenticated = self.auth_manager.is_authenticated()
        if authenticated and not self.db.is_month_synced(year, month):
            await self.sync_month(year, month, force=False)

        range_start, range_end = month_grid_bounds(year, month)
        calendars = self.db.list_calendars(selected_only=True)
        events = self.db.get_events_in_range(range_start, range_end, selected_only=True)
        sync_state = self.db.get_sync_state()

        status_value = sync_state.get("status", "not_authenticated")
        if not authenticated and status_value == "connected":
            status_value = "not_authenticated"

        from_cache = status_value in ("offline_cache", "rate_limited", "reauth_required", "error")

        return {
            "year": year,
            "month": month,
            "timezone": self.settings.timezone,
            "calendars": [
                {
                    "id": c["id"],
                    "summary": c["summary"],
                    "color": c["background_color"],
                    "is_primary": bool(c["is_primary"]),
                    "selected": bool(c["selected"]),
                }
                for c in calendars
            ],
            "events": [
                {
                    "id": e["id"],
                    "calendar_id": e["calendar_id"],
                    "calendar_name": e["calendar_name"],
                    "instance_date": e["instance_date"],
                    "title": e["title"],
                    "start_time": e["start_time"],
                    "end_time": e["end_time"],
                    "is_all_day": bool(e["is_all_day"]),
                    "is_multi_day": bool(e["is_multi_day"]),
                    "day_index": int(e["day_index"]),
                    "total_days": int(e["total_days"]),
                    "color": e["color"],
                    "location": e["location"],
                }
                for e in events
            ],
            "sync_status": {
                "status": status_value,
                "authenticated": authenticated,
                "client_secret_configured": self.auth_manager.is_client_secret_configured(),
                "last_success_at": sync_state.get("last_success_at"),
                "last_attempt_at": sync_state.get("last_attempt_at"),
                "error_code": sync_state.get("error_code"),
                "message": sync_state.get("error_message"),
                "from_cache": from_cache,
            },
        }
