from __future__ import annotations

from fastapi.testclient import TestClient
from pydantic import ValidationError
import pytest

from app.config import Settings
from app.db import CacheDB
from app.google_auth import GoogleAuthManager
from app.main import create_app
from app.token_store import TokenStore


def test_host_must_be_loopback_127_0_0_1(tmp_path):
    with pytest.raises(ValidationError):
        Settings(host="0.0.0.0", data_dir=tmp_path / "data", log_dir=tmp_path / "logs")

    with pytest.raises(ValidationError):
        Settings(host="localhost", data_dir=tmp_path / "data", log_dir=tmp_path / "logs")

    cfg = Settings(host="127.0.0.1", data_dir=tmp_path / "data", log_dir=tmp_path / "logs")
    assert cfg.host == "127.0.0.1"


def test_api_cors_pna_headers_and_no_secret_exposure(tmp_path):
    data_dir = tmp_path / "data"
    data_dir.mkdir(parents=True, exist_ok=True)
    client_secret_file = data_dir / "client_secret.json"
    client_secret_file.write_text(
        '{"installed":{"client_id":"cid-secret-check","client_secret":"SUPER_SECRET_CLIENT_VALUE"}}',
        encoding="utf-8",
    )

    cfg = Settings(
        host="127.0.0.1",
        port=18420,
        data_dir=data_dir,
        log_dir=tmp_path / "logs",
        client_secret_path=client_secret_file,
    )
    db = CacheDB(cfg.db_path)
    token_store = TokenStore(cfg.token_path)
    token_store.save_token(
        {
            "token": "ya29.SECRET_ACCESS_TOKEN_12345",
            "refresh_token": "1//SECRET_REFRESH_TOKEN_67890",
            "client_id": "cid-secret-check",
            "client_secret": "SUPER_SECRET_CLIENT_VALUE",
        }
    )
    auth_mgr = GoogleAuthManager(cfg, token_store)
    app = create_app(
        settings=cfg,
        db=db,
        auth_manager=auth_mgr,
        enable_background_sync=False,
    )

    with TestClient(app) as client:
        # CORS + Private Network Access preflight from Wallpaper Engine (Origin: null)
        preflight = client.options(
            "/api/calendar/month",
            headers={
                "Origin": "null",
                "Access-Control-Request-Method": "GET",
                "Access-Control-Request-Private-Network": "true",
            },
        )
        assert preflight.status_code == 200
        assert preflight.headers.get("access-control-allow-origin") == "*"
        assert preflight.headers.get("access-control-allow-private-network") == "true"

        health = client.get("/api/health", headers={"Origin": "null"})
        assert health.status_code == 200
        assert health.headers.get("access-control-allow-private-network") == "true"
        health_body = health.text
        assert "SECRET_ACCESS_TOKEN" not in health_body
        assert "SECRET_REFRESH_TOKEN" not in health_body
        assert "SUPER_SECRET_CLIENT_VALUE" not in health_body

        # Pre-populate DB cache and query month endpoint without hitting Google
        db.upsert_calendars([{"id": "c1", "summary": "업무", "background_color": "#3b82f6", "is_primary": True}])
        db.mark_month_synced(2026, 12)
        month_res = client.get("/api/calendar/month?year=2026&month=12")
        assert month_res.status_code == 200
        assert "SECRET_ACCESS_TOKEN" not in month_res.text
        assert "SECRET_REFRESH_TOKEN" not in month_res.text
        assert "SUPER_SECRET_CLIENT_VALUE" not in month_res.text

        setup_res = client.get("/setup")
        assert setup_res.status_code == 200
        assert "Desktop Calendar Glass" in setup_res.text
        assert "SECRET_REFRESH_TOKEN" not in setup_res.text
        assert "SUPER_SECRET_CLIENT_VALUE" not in setup_res.text

        wallpaper_res = client.get("/")
        assert wallpaper_res.status_code == 200
        assert "calendar-shell" in wallpaper_res.text
