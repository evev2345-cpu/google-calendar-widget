"""Google Calendar API v3 client wrapper with pagination and color palette lookup."""

from __future__ import annotations

from typing import Any

from google.oauth2.credentials import Credentials
from googleapiclient.discovery import build


DEFAULT_COLOR_PALETTE: dict[str, str] = {
    "1": "#7986cb",
    "2": "#33b679",
    "3": "#8e24aa",
    "4": "#e67c73",
    "5": "#f6bf26",
    "6": "#f4511e",
    "7": "#039be5",
    "8": "#616161",
    "9": "#3f51b5",
    "10": "#0b8043",
    "11": "#d50000",
}


class GoogleCalendarClient:
    """Thin wrapper over googleapiclient Calendar v3 API."""

    def __init__(self, credentials: Credentials) -> None:
        self._service = build(
            "calendar",
            "v3",
            credentials=credentials,
            cache_discovery=False,
        )

    def get_primary_email(self) -> str | None:
        try:
            resp = self._service.calendarList().get(calendarId="primary").execute()
            email = resp.get("id")
            return str(email) if email else None
        except Exception:
            return None

    def list_calendars(self) -> list[dict[str, Any]]:
        calendars: list[dict[str, Any]] = []
        page_token: str | None = None
        while True:
            resp = (
                self._service.calendarList()
                .list(pageToken=page_token, showHidden=False)
                .execute()
            )
            for item in resp.get("items", []):
                calendars.append(
                    {
                        "id": item["id"],
                        "summary": item.get("summaryOverride")
                        or item.get("summary")
                        or "Calendar",
                        "background_color": item.get("backgroundColor") or "#3b82f6",
                        "foreground_color": item.get("foregroundColor") or "#ffffff",
                        "is_primary": bool(item.get("primary", False)),
                        "selected": 1 if item.get("selected", True) else 0,
                    }
                )
            page_token = resp.get("nextPageToken")
            if not page_token:
                break
        return calendars

    def get_event_colors(self) -> dict[str, str]:
        palette = dict(DEFAULT_COLOR_PALETTE)
        try:
            resp = self._service.colors().get().execute()
            for color_id, info in (resp.get("event") or {}).items():
                bg = info.get("background")
                if bg:
                    palette[str(color_id)] = bg
        except Exception:
            pass
        return palette

    def list_events(
        self,
        calendar_id: str,
        time_min_iso: str,
        time_max_iso: str,
    ) -> list[dict[str, Any]]:
        events: list[dict[str, Any]] = []
        page_token: str | None = None
        while True:
            resp = (
                self._service.events()
                .list(
                    calendarId=calendar_id,
                    timeMin=time_min_iso,
                    timeMax=time_max_iso,
                    singleEvents=True,
                    orderBy="startTime",
                    maxResults=2500,
                    pageToken=page_token,
                )
                .execute()
            )
            events.extend(resp.get("items", []))
            page_token = resp.get("nextPageToken")
            if not page_token:
                break
        return events
