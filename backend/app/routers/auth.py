"""Google OAuth 2.0 login, callback, and logout routes."""

from __future__ import annotations

from urllib.parse import quote

from fastapi import APIRouter, Query, Request
from fastapi.responses import RedirectResponse

from app.google_auth import ClientSecretMissingError, OAuthStateError

router = APIRouter(prefix="/auth", tags=["auth"])


@router.get("/login")
async def auth_login(request: Request) -> RedirectResponse:
    auth_manager = request.app.state.auth_manager
    try:
        auth_url, _state = auth_manager.create_authorization_url()
        return RedirectResponse(url=auth_url, status_code=302)
    except ClientSecretMissingError as exc:
        return RedirectResponse(url=f"/setup?error={quote(str(exc))}", status_code=302)
    except Exception as exc:
        return RedirectResponse(url=f"/setup?error={quote(f'OAuth 시작 실패: {exc}')}", status_code=302)


@router.get("/callback")
async def auth_callback(
    request: Request,
    state: str | None = Query(default=None),
    code: str | None = Query(default=None),
    error: str | None = Query(default=None),
) -> RedirectResponse:
    if error:
        return RedirectResponse(url=f"/setup?error={quote(error)}", status_code=302)
    if not state or not code:
        return RedirectResponse(
            url=f"/setup?error={quote('인증 코드 또는 state가 누락되었습니다.')}",
            status_code=302,
        )

    auth_manager = request.app.state.auth_manager
    sync_service = request.app.state.sync_service
    try:
        account_id, _creds = auth_manager.exchange_code(state=state, code=code)
        await sync_service.sync_current_window(force=True)
        return RedirectResponse(
            url=f"/setup?connected=1&account={quote(account_id)}",
            status_code=302,
        )
    except OAuthStateError as exc:
        return RedirectResponse(url=f"/setup?error={quote(str(exc))}", status_code=302)
    except Exception as exc:
        return RedirectResponse(
            url=f"/setup?error={quote(f'토큰 교환 실패: {exc}')}", status_code=302
        )


@router.post("/logout")
async def auth_logout(
    request: Request,
    account: str | None = Query(default=None),
) -> dict:
    auth_manager = request.app.state.auth_manager
    db = request.app.state.db
    sync_service = request.app.state.sync_service

    if account:
        auth_manager.logout(account_id=account)
        db.delete_account_data(account)
        if auth_manager.is_authenticated():
            await sync_service.sync_current_window(force=True)
        else:
            db.clear_all_calendar_data()
            db.update_sync_state(
                status="not_authenticated",
                last_success_at=None,
                error_code=None,
                error_message=None,
                backoff_until=None,
                consecutive_failures=0,
                preserve_last_success=False,
            )
    else:
        auth_manager.logout()
        db.clear_all_calendar_data()
        db.update_sync_state(
            status="not_authenticated",
            last_success_at=None,
            error_code=None,
            error_message=None,
            backoff_until=None,
            consecutive_failures=0,
            preserve_last_success=False,
        )
    return {"ok": True, "authenticated": auth_manager.is_authenticated()}
