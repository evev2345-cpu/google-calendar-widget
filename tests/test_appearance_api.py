from __future__ import annotations

from datetime import date

from fastapi.testclient import TestClient

from app.config import Settings
from app.db import CacheDB
from app.google_auth import GoogleAuthManager
from app.main import create_app
from app.routers.appearance import MAX_IMAGE_BYTES
from app.token_store import TokenStore

# Minimal valid magic headers for testing image upload validation
VALID_PNG = b"\x89PNG\r\n\x1a\n" + b"\x00" * 32
VALID_JPEG = b"\xff\xd8\xff\xe0" + b"\x00" * 32
VALID_WEBP = b"RIFF\x24\x00\x00\x00WEBP" + b"\x00" * 24


def _build_test_app(tmp_path):
    data_dir = tmp_path / "data"
    data_dir.mkdir(parents=True, exist_ok=True)
    cfg = Settings(
        host="127.0.0.1",
        port=18420,
        data_dir=data_dir,
        log_dir=tmp_path / "logs",
        client_secret_path=data_dir / "client_secret.json",
    )
    db = CacheDB(cfg.db_path)
    token_store = TokenStore(cfg.token_path)
    token_store.save_token(
        {
            "token": "ya29.keep-me",
            "refresh_token": "1//keep-me-refresh",
            "client_id": "cid",
            "client_secret": "csec",
        }
    )
    db.upsert_calendars(
        [{"id": "c1", "summary": "업무", "background_color": "#3b82f6", "is_primary": True}]
    )
    db.replace_events_in_range(
        date(2026, 12, 1),
        date(2026, 12, 31),
        ["c1"],
        [
            {
                "id": "e1",
                "calendar_id": "c1",
                "instance_date": "2026-12-04",
                "title": "보존 테스트 일정",
                "start_time": "10:00",
                "end_time": "11:00",
                "start_iso": "2026-12-04T10:00:00+09:00",
                "end_iso": "2026-12-04T11:00:00+09:00",
                "is_all_day": False,
                "is_multi_day": False,
                "color": "#3b82f6",
            }
        ],
    )
    db.mark_month_synced(2026, 12)
    auth_mgr = GoogleAuthManager(cfg, token_store)
    app = create_app(
        settings=cfg,
        db=db,
        auth_manager=auth_mgr,
        enable_background_sync=False,
    )
    return app, cfg, db, token_store


def test_appearance_save_reset_and_preserves_calendar_and_auth(tmp_path):
    app, _cfg, db, token_store = _build_test_app(tmp_path)
    with TestClient(app) as client:
        res_default = client.get("/api/appearance")
        assert res_default.status_code == 200
        body = res_default.json()
        assert body["background_mode"] == "default"
        assert body["bg_blur"] == 0
        assert body["glass_blur"] == 24

        update_payload = {
            "background_mode": "solid",
            "background_color": "#2C2520",
            "image_fit": "contain",
            "bg_blur": 12,
            "bg_darken": 35,
            "bg_brightness": 115,
            "glass_opacity": 0,
            "glass_blur": 32,
            "glass_sheen": 85,
            "glass_tone": "light",
            "widget_backdrop": "acrylic",
            "ui_text_scale": 125,
            "event_text_scale": 115,
            "auto_text_scale": True,
            "language": "en",
        }
        res_save = client.post("/api/appearance", json=update_payload)
        assert res_save.status_code == 200
        saved = res_save.json()
        assert saved["background_mode"] == "solid"
        assert saved["background_color"] == "#2c2520"
        assert saved["bg_blur"] == 12
        assert saved["glass_opacity"] == 0
        assert saved["glass_blur"] == 32
        assert saved["glass_sheen"] == 85
        assert saved["glass_tone"] == "light"
        assert saved["widget_backdrop"] == "clear"
        assert saved["ui_text_scale"] == 125
        assert saved["event_text_scale"] == 115
        assert saved["auto_text_scale"] is True
        assert saved["language"] == "en"

        # Persisted across GET
        res_after = client.get("/api/appearance")
        assert res_after.json()["bg_darken"] == 35
        assert res_after.json()["glass_sheen"] == 85
        assert res_after.json()["ui_text_scale"] == 125
        assert res_after.json()["event_text_scale"] == 115
        assert res_after.json()["auto_text_scale"] is True
        assert res_after.json()["language"] == "en"
        assert res_after.json()["widget_backdrop"] == "clear"

        # Reset restores defaults while preserving auth and cached events
        res_reset = client.post("/api/appearance/reset")
        assert res_reset.status_code == 200
        assert res_reset.json()["background_mode"] == "default"
        assert res_reset.json()["bg_blur"] == 0
        assert res_reset.json()["glass_sheen"] == 70
        assert res_reset.json()["ui_text_scale"] == 100
        assert res_reset.json()["event_text_scale"] == 100
        assert res_reset.json()["auto_text_scale"] is False
        assert res_reset.json()["language"] == "auto"
        assert res_reset.json()["widget_backdrop"] == "clear"

    assert token_store.has_token() is True
    assert len(db.get_events_in_range(date(2026, 12, 1), date(2026, 12, 31))) == 1


def test_background_image_upload_formats_and_security(tmp_path):
    app, cfg, _db, _token_store = _build_test_app(tmp_path)
    bg_dir = cfg.data_dir / "backgrounds"

    with TestClient(app) as client:
        # 1. Valid PNG + path traversal filename sanitized to backgrounds/custom_bg.png
        res_png = client.post(
            "/api/appearance/background-image",
            files={"file": ("../../evil_name.png", VALID_PNG, "image/png")},
        )
        assert res_png.status_code == 200
        assert res_png.json()["has_custom_image"] is True
        assert res_png.json()["background_mode"] == "image"
        assert (bg_dir / "custom_bg.png").is_file()
        assert not (cfg.data_dir / "evil_name.png").exists()

        img_get = client.get("/api/appearance/background-image")
        assert img_get.status_code == 200
        assert img_get.content == VALID_PNG

        # 2. Valid JPEG replaces PNG cleanly
        res_jpg = client.post(
            "/api/appearance/background-image",
            files={"file": ("photo.jpeg", VALID_JPEG, "image/jpeg")},
        )
        assert res_jpg.status_code == 200
        assert (bg_dir / "custom_bg.jpg").is_file()
        assert not (bg_dir / "custom_bg.png").exists()

        # 3. Valid WebP replaces JPEG cleanly
        res_webp = client.post(
            "/api/appearance/background-image",
            files={"file": ("scene.webp", VALID_WEBP, "image/webp")},
        )
        assert res_webp.status_code == 200
        assert (bg_dir / "custom_bg.webp").is_file()
        assert not (bg_dir / "custom_bg.jpg").exists()

        # 4. Spoofed extension (.png with HTML payload) rejected with 400
        res_spoof = client.post(
            "/api/appearance/background-image",
            files={"file": ("fake.png", b"<html><script>alert(1)</script></html>", "image/png")},
        )
        assert res_spoof.status_code == 400

        # 5. Disallowed extension (.svg) rejected with 400
        res_svg = client.post(
            "/api/appearance/background-image",
            files={"file": ("vector.svg", b"<svg></svg>", "image/svg+xml")},
        )
        assert res_svg.status_code == 400

        # 6. Oversized image (> 20MB) rejected with 413
        oversized = b"\x89PNG\r\n\x1a\n" + (b"\x00" * (MAX_IMAGE_BYTES + 64))
        res_big = client.post(
            "/api/appearance/background-image",
            files={"file": ("huge.png", oversized, "image/png")},
        )
        assert res_big.status_code == 413
