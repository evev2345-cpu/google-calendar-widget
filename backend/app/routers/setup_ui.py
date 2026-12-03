"""Local setup UI route."""

from __future__ import annotations

from fastapi import APIRouter, Request
from fastapi.responses import HTMLResponse

router = APIRouter(tags=["setup"])


@router.get("/setup", response_class=HTMLResponse)
async def setup_page(request: Request) -> HTMLResponse:
    settings = request.app.state.settings
    html_path = settings.templates_dir / "setup.html"
    return HTMLResponse(content=html_path.read_text(encoding="utf-8"))
