"""FastAPI application factory, CORS/PNA middleware, background 5-min sync, and static mount."""

from __future__ import annotations

import asyncio
from contextlib import asynccontextmanager
import logging
from typing import AsyncIterator

from fastapi import FastAPI, Request
from fastapi.middleware.cors import CORSMiddleware
from fastapi.staticfiles import StaticFiles

from app.config import Settings
from app.db import CacheDB
from app.google_auth import GoogleAuthManager
from app.routers import appearance as appearance_router
from app.routers import auth as auth_router
from app.routers import calendar as calendar_router
from app.routers import setup_ui as setup_ui_router
from app.sync_service import SyncService
from app.token_store import TokenStore

logger = logging.getLogger("dcg.app")


def create_app(
    *,
    settings: Settings | None = None,
    db: CacheDB | None = None,
    auth_manager: GoogleAuthManager | None = None,
    sync_service: SyncService | None = None,
    enable_background_sync: bool = True,
) -> FastAPI:
    cfg = settings or Settings()
    cfg.ensure_runtime_dirs()

    cache_db = db or CacheDB(cfg.db_path)
    token_store = TokenStore(cfg.token_path)
    oauth_mgr = auth_manager or GoogleAuthManager(cfg, token_store)
    sync_svc = sync_service or SyncService(cfg, cache_db, oauth_mgr)

    @asynccontextmanager
    async def lifespan(fastapi_app: FastAPI) -> AsyncIterator[None]:
        stop_event = asyncio.Event()
        task: asyncio.Task | None = None

        async def _sync_loop() -> None:
            while not stop_event.is_set():
                if oauth_mgr.is_authenticated():
                    await sync_svc.sync_current_window(force=False)
                try:
                    await asyncio.wait_for(
                        stop_event.wait(),
                        timeout=float(cfg.sync_interval_seconds),
                    )
                except asyncio.TimeoutError:
                    continue

        if enable_background_sync:
            task = asyncio.create_task(_sync_loop())

        try:
            yield
        finally:
            stop_event.set()
            if task is not None:
                task.cancel()
                try:
                    await task
                except asyncio.CancelledError:
                    pass

    app = FastAPI(
        title="Desktop Calendar Glass Backend",
        version="1.0.0",
        docs_url=None,
        redoc_url=None,
        lifespan=lifespan,
    )

    app.state.settings = cfg
    app.state.db = cache_db
    app.state.auth_manager = oauth_mgr
    app.state.sync_service = sync_svc

    # Allow local file:// Web Wallpaper (Origin: null) and localhost URL mode without credentials
    app.add_middleware(
        CORSMiddleware,
        allow_origins=["*"],
        allow_credentials=False,
        allow_methods=["GET", "POST", "OPTIONS"],
        allow_headers=["*"],
        allow_private_network=True,
    )

    @app.middleware("http")
    async def private_network_access_header(request: Request, call_next):
        response = await call_next(request)
        response.headers["Access-Control-Allow-Private-Network"] = "true"
        return response

    app.include_router(calendar_router.router)
    app.include_router(auth_router.router)
    app.include_router(appearance_router.router)
    app.include_router(setup_ui_router.router)

    if cfg.wallpaper_dir.is_dir():
        app.mount(
            "/",
            StaticFiles(directory=str(cfg.wallpaper_dir), html=True),
            name="wallpaper",
        )

    return app


app = create_app()
