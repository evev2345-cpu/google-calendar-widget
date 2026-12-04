"""Calendar data, health, and manual sync API endpoints."""

from __future__ import annotations

from datetime import date, datetime
from zoneinfo import ZoneInfo

from fastapi import APIRouter, HTTPException, Query, Request
from googleapiclient.errors import HttpError

from app.google_auth import ReauthRequiredError
from app.google_calendar import GoogleCalendarClient
from app.schemas import (
    CalendarSelectionRequest,
    CreateEventRequest,
    HealthResponse,
    MonthCalendarResponse,
)

router = APIRouter(prefix="/api", tags=["calendar"])


@router.get("/health", response_model=HealthResponse)
async def get_health(request: Request) -> HealthResponse:
    settings = request.app.state.settings
    db = request.app.state.db
    auth_manager = request.app.state.auth_manager
    state = db.get_sync_state()

    return HealthResponse(
        status="ok",
        host=settings.host,
        port=settings.port,
        authenticated=auth_manager.is_authenticated(),
        client_secret_configured=auth_manager.is_client_secret_configured(),
        sync_status=state.get("status", "not_authenticated"),
        last_success_at=state.get("last_success_at"),
    )


@router.get("/calendar/month", response_model=MonthCalendarResponse)
async def get_month_calendar(
    request: Request,
    year: int = Query(..., ge=1970, le=2100),
    month: int = Query(..., ge=1, le=12),
) -> MonthCalendarResponse:
    sync_service = request.app.state.sync_service
    payload = await sync_service.get_month_view(year, month)
    return MonthCalendarResponse(**payload)


@router.get("/accounts")
async def list_accounts(request: Request) -> dict:
    auth_manager = request.app.state.auth_manager
    accounts = (
        auth_manager.list_accounts()
        if hasattr(auth_manager, "list_accounts")
        else []
    )
    return {"accounts": accounts}


@router.get("/calendars")
async def list_calendars(request: Request) -> dict:
    db = request.app.state.db
    calendars = db.list_calendars(selected_only=False)
    return {
        "calendars": [
            {
                "id": c["id"],
                "summary": c["summary"],
                "color": c["background_color"],
                "is_primary": bool(c["is_primary"]),
                "selected": bool(c["selected"]),
                "account_email": c.get("account_email", ""),
            }
            for c in calendars
        ]
    }


@router.post("/calendars/selection")
async def update_calendar_selection(
    request: Request, body: CalendarSelectionRequest
) -> dict:
    db = request.app.state.db
    db.set_calendar_selections(body.selected_ids)
    db.clear_synced_windows()
    return {"ok": True, "selected_count": len(body.selected_ids)}


@router.post("/sync")
async def trigger_sync(
    request: Request,
    year: int | None = Query(default=None, ge=1970, le=2100),
    month: int | None = Query(default=None, ge=1, le=12),
) -> dict:
    sync_service = request.app.state.sync_service
    settings = request.app.state.settings
    if year is not None and month is not None:
        today = datetime.now(ZoneInfo(settings.timezone)).date()
        if year == today.year and month == today.month:
            state = await sync_service.sync_current_window(force=True)
        else:
            state = await sync_service.sync_month(year, month, force=True)
    else:
        state = await sync_service.sync_current_window(force=True)

    return {
        "ok": state.get("status") == "connected",
        "status": state.get("status"),
        "last_success_at": state.get("last_success_at"),
        "message": state.get("error_message"),
    }


def _resolve_account_for_calendar(db, calendar_id: str) -> str | None:
    for cal in db.list_calendars(selected_only=False):
        if cal["id"] == calendar_id:
            acc = cal.get("account_email")
            return str(acc) if acc else None
    return None


@router.post("/events")
async def create_calendar_event(request: Request, body: CreateEventRequest) -> dict:
    db = request.app.state.db
    auth_manager = request.app.state.auth_manager
    sync_service = request.app.state.sync_service
    settings = request.app.state.settings

    account_id = _resolve_account_for_calendar(db, body.calendar_id)
    try:
        creds = auth_manager.get_valid_credentials(account_id)
        client = GoogleCalendarClient(creds)
        created = client.create_event(
            body.calendar_id,
            title=body.title,
            date_str=body.date,
            is_all_day=body.is_all_day,
            start_time=body.start_time,
            end_time=body.end_time,
            timezone_name=settings.timezone,
            location=body.location,
        )
    except ReauthRequiredError as exc:
        raise HTTPException(status_code=401, detail=str(exc)) from exc
    except HttpError as exc:
        status_code = getattr(exc.resp, "status", 500)
        text = str(exc)
        if status_code == 403 and (
            "insufficient" in text.lower() or "scope" in text.lower() or "forbidden" in text.lower()
        ):
            raise HTTPException(status_code=403, detail="scope_upgrade_required") from exc
        raise HTTPException(status_code=status_code, detail="google_calendar_error") from exc

    parsed_date = date.fromisoformat(body.date)
    await sync_service.sync_month(parsed_date.year, parsed_date.month, force=True)
    return {"ok": True, "event_id": created.get("id", "")}


@router.delete("/events/{event_id}")
async def delete_calendar_event(
    request: Request,
    event_id: str,
    calendar_id: str = Query(..., min_length=1),
    year: int | None = Query(default=None, ge=1970, le=2100),
    month: int | None = Query(default=None, ge=1, le=12),
) -> dict:
    db = request.app.state.db
    auth_manager = request.app.state.auth_manager
    sync_service = request.app.state.sync_service

    account_id = _resolve_account_for_calendar(db, calendar_id)
    try:
        creds = auth_manager.get_valid_credentials(account_id)
        GoogleCalendarClient(creds).delete_event(calendar_id, event_id)
    except ReauthRequiredError as exc:
        raise HTTPException(status_code=401, detail=str(exc)) from exc
    except HttpError as exc:
        status_code = getattr(exc.resp, "status", 500)
        text = str(exc)
        if status_code == 403 and (
            "insufficient" in text.lower() or "scope" in text.lower() or "forbidden" in text.lower()
        ):
            raise HTTPException(status_code=403, detail="scope_upgrade_required") from exc
        raise HTTPException(status_code=status_code, detail="google_calendar_error") from exc

    if year is not None and month is not None:
        await sync_service.sync_month(year, month, force=True)
    else:
        await sync_service.sync_current_window(force=True)
    return {"ok": True}
