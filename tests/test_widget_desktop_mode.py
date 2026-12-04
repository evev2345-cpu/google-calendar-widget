"""Unit tests for Desktop Mode state persistence, mode switching, and Win32 cleanup."""

from __future__ import annotations

import logging
from pathlib import Path
import sys
from unittest.mock import patch

REPO_ROOT = Path(__file__).resolve().parents[1]
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))

from widget import run_widget


def test_window_state_persists_desktop_and_widget_modes(tmp_path: Path, monkeypatch) -> None:
    monkeypatch.setattr(run_widget, "DATA_DIR", tmp_path)
    monkeypatch.setattr(run_widget, "GEOMETRY_PATH", tmp_path / "widget_window.json")

    run_widget._save_window_state({"x": -1400, "y": 120, "width": 1100, "height": 720}, "desktop")
    loaded = run_widget._load_window_state()
    assert loaded == {
        "x": -1400,
        "y": 120,
        "width": 1100,
        "height": 720,
        "mode": "desktop",
    }

    run_widget._save_window_state({"x": 200, "y": 80, "width": 1280, "height": 800}, "widget")
    loaded2 = run_widget._load_window_state()
    assert loaded2["mode"] == "widget"
    assert loaded2["x"] == 200


def test_controller_mode_switch_preserves_rect_and_cleans_up_on_quit(tmp_path: Path, monkeypatch) -> None:
    monkeypatch.setattr(run_widget, "DATA_DIR", tmp_path)
    monkeypatch.setattr(run_widget, "GEOMETRY_PATH", tmp_path / "widget_window.json")

    logger = logging.getLogger("test.dcg.widget")
    initial = {"x": 150, "y": 90, "width": 1200, "height": 760, "mode": "widget"}
    ctrl = run_widget.WidgetController(logger, initial)
    ctrl.hwnd = 12345

    with (
        patch.object(run_widget.w32, "get_window_rect", return_value=(150, 90, 1200, 760)),
        patch.object(run_widget.w32, "get_virtual_screen_rect", return_value=(0, 0, 1920, 1080)),
        patch.object(
            run_widget.w32,
            "attach_to_desktop_mode",
            return_value=(True, 99999, "win11_raised_workerw"),
        ) as mock_attach,
        patch.object(run_widget.w32, "detach_from_desktop_mode") as mock_detach,
        patch.object(run_widget.w32, "cleanup_desktop_window") as mock_cleanup,
    ):
        assert ctrl.set_mode("desktop") == "desktop"
        assert ctrl.unlocked is False
        assert ctrl._desktop_parent_hwnd == 99999
        mock_attach.assert_called_once()
        assert run_widget._load_window_state()["mode"] == "desktop"

        # Left-click tray while in desktop mode switches back to widget mode
        ctrl.switch_to_widget_mode()
        assert ctrl.mode == "widget"
        assert ctrl._desktop_parent_hwnd == 0
        mock_detach.assert_called_once()
        assert run_widget._load_window_state()["mode"] == "widget"

        # Switch back to desktop mode then quit -> must clean up WorkerW parent safely
        ctrl.set_mode("desktop")
        ctrl.quit_widget()
        mock_cleanup.assert_called_once_with(12345, 99999)
        assert run_widget._load_window_state()["mode"] == "desktop"


def test_create_and_delete_event_endpoints(tmp_path: Path) -> None:
    from fastapi.testclient import TestClient

    backend_dir = REPO_ROOT / "backend"
    if str(backend_dir) not in sys.path:
        sys.path.insert(0, str(backend_dir))

    from app.config import Settings
    from app.main import create_app

    settings = Settings(
        data_dir=tmp_path / "data",
        log_dir=tmp_path / "logs",
        client_secret_path=tmp_path / "data" / "client_secret.json",
    )
    app = create_app(settings=settings)

    class _FakeClient:
        def __init__(self, _creds):
            pass

        def create_event(self, calendar_id, **kwargs):
            return {"id": "evt_created_1", "calendar_id": calendar_id, **kwargs}

        def delete_event(self, calendar_id, event_id):
            return None

    async def _noop_sync(*_args, **_kwargs):
        return {"status": "connected"}

    with (
        patch.object(app.state.auth_manager, "get_valid_credentials", return_value=object()),
        patch("app.routers.calendar.GoogleCalendarClient", _FakeClient),
        patch.object(app.state.sync_service, "sync_month", side_effect=_noop_sync),
    ):
        client = TestClient(app)
        resp = client.post(
            "/api/events",
            json={
                "calendar_id": "primary",
                "title": "테스트 미팅",
                "date": "2026-12-10",
                "is_all_day": False,
                "start_time": "14:00",
                "end_time": "15:00",
            },
        )
        assert resp.status_code == 200
        assert resp.json() == {"ok": True, "event_id": "evt_created_1"}

        del_resp = client.delete("/api/events/evt_created_1?calendar_id=primary&year=2026&month=12")
        assert del_resp.status_code == 200
        assert del_resp.json() == {"ok": True}
