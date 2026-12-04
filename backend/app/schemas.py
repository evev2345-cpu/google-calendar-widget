"""Pydantic response/request schemas (explicitly free of tokens or client secrets)."""

from __future__ import annotations

from pydantic import BaseModel, Field


class CalendarLegendItem(BaseModel):
    id: str
    summary: str
    color: str
    is_primary: bool = False
    selected: bool = True


class CalendarEventItem(BaseModel):
    id: str
    calendar_id: str
    calendar_name: str
    instance_date: str
    title: str
    start_time: str
    end_time: str
    is_all_day: bool
    is_multi_day: bool
    day_index: int = 1
    total_days: int = 1
    color: str
    location: str = ""


class SyncStatusResponse(BaseModel):
    status: str
    authenticated: bool
    client_secret_configured: bool
    last_success_at: str | None = None
    last_attempt_at: str | None = None
    error_code: str | None = None
    message: str | None = None
    from_cache: bool = False


class MonthCalendarResponse(BaseModel):
    year: int
    month: int
    timezone: str
    calendars: list[CalendarLegendItem]
    events: list[CalendarEventItem]
    sync_status: SyncStatusResponse


class HealthResponse(BaseModel):
    status: str = "ok"
    host: str
    port: int
    authenticated: bool
    client_secret_configured: bool
    sync_status: str
    last_success_at: str | None = None


class CalendarSelectionRequest(BaseModel):
    selected_ids: list[str] = Field(default_factory=list)


class CreateEventRequest(BaseModel):
    calendar_id: str = Field(min_length=1)
    title: str = Field(min_length=1, max_length=200)
    date: str = Field(pattern=r"^\d{4}-\d{2}-\d{2}$")
    is_all_day: bool = False
    start_time: str | None = Field(default=None, pattern=r"^\d{2}:\d{2}$")
    end_time: str | None = Field(default=None, pattern=r"^\d{2}:\d{2}$")
    location: str = Field(default="", max_length=200)
