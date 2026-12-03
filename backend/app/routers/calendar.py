"""Calendar data, health, and manual sync API endpoints."""

from __future__ import annotations

from datetime import datetime
from zoneinfo import ZoneInfo

from fastapi import APIRouter, Query, Request

from app.schemas import CalendarSelectionRequest, HealthResponse, MonthCalendarResponse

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
