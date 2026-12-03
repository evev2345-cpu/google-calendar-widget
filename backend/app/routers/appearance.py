"""Appearance settings and secure local background image upload/serving endpoints."""

from __future__ import annotations

from datetime import datetime, timezone
import json
from pathlib import Path
import re
from typing import Literal

from fastapi import APIRouter, File, HTTPException, Request, UploadFile
from fastapi.responses import FileResponse
from pydantic import BaseModel, Field, field_validator

router = APIRouter(prefix="/api/appearance", tags=["appearance"])

MAX_IMAGE_BYTES = 20 * 1024 * 1024  # 20 MB
ALLOWED_EXTENSIONS: dict[str, tuple[str, str]] = {
    ".jpg": (".jpg", "image/jpeg"),
    ".jpeg": (".jpg", "image/jpeg"),
    ".png": (".png", "image/png"),
    ".webp": (".webp", "image/webp"),
}
ALLOWED_MIME_TYPES = {"image/jpeg", "image/jpg", "image/png", "image/webp"}
HEX_COLOR_RE = re.compile(r"^#[0-9a-fA-F]{6}$")


def _utc_now_iso() -> str:
    return datetime.now(timezone.utc).isoformat()


class AppearanceUpdateRequest(BaseModel):
    background_mode: Literal["default", "image", "solid"] = "default"
    background_color: str = "#1c2430"
    image_fit: Literal["cover", "contain"] = "cover"
    bg_blur: int = Field(default=0, ge=0, le=30)
    bg_darken: int = Field(default=18, ge=0, le=70)
    bg_brightness: int = Field(default=100, ge=50, le=150)
    glass_opacity: int = Field(default=32, ge=0, le=80)
    glass_blur: int = Field(default=24, ge=0, le=40)
    glass_sheen: int = Field(default=70, ge=0, le=100)
    glass_tone: Literal["dark", "light"] = "dark"
    widget_backdrop: Literal["clear"] = "clear"
    ui_text_scale: int = Field(default=100, ge=75, le=150)
    event_text_scale: int = Field(default=100, ge=75, le=150)
    auto_text_scale: bool = False
    language: Literal["auto", "ko", "en"] = "auto"

    @field_validator("widget_backdrop", mode="before")
    @classmethod
    def normalize_widget_backdrop(cls, _value: object) -> str:
        return "clear"

    @field_validator("background_color")
    @classmethod
    def validate_hex_color(cls, value: str) -> str:
        cleaned = value.strip()
        if not HEX_COLOR_RE.match(cleaned):
            raise ValueError("background_color must be a #RRGGBB hex color")
        return cleaned.lower()


class AppearanceSettings(AppearanceUpdateRequest):
    has_custom_image: bool = False
    image_version: str | None = None
    updated_at: str = Field(default_factory=_utc_now_iso)


def _settings_path(request: Request) -> Path:
    return request.app.state.settings.data_dir / "appearance.json"


def _backgrounds_dir(request: Request) -> Path:
    bg_dir = request.app.state.settings.data_dir / "backgrounds"
    bg_dir.mkdir(parents=True, exist_ok=True)
    return bg_dir


def _find_custom_image(bg_dir: Path) -> tuple[Path | None, str | None]:
    for ext, (_norm_ext, media_type) in (
        (".png", (".png", "image/png")),
        (".jpg", (".jpg", "image/jpeg")),
        (".webp", (".webp", "image/webp")),
    ):
        candidate = bg_dir / f"custom_bg{ext}"
        if candidate.is_file() and candidate.stat().st_size > 0:
            return candidate, media_type
    return None, None


def _detect_magic_format(data: bytes) -> str | None:
    if len(data) >= 3 and data[:3] == b"\xff\xd8\xff":
        return ".jpg"
    if len(data) >= 8 and data[:8] == b"\x89PNG\r\n\x1a\n":
        return ".png"
    if len(data) >= 12 and data[:4] == b"RIFF" and data[8:12] == b"WEBP":
        return ".webp"
    return None


def _load_appearance(request: Request) -> AppearanceSettings:
    path = _settings_path(request)
    bg_dir = _backgrounds_dir(request)
    img_path, _media = _find_custom_image(bg_dir)
    has_image = img_path is not None

    raw_data: dict = {}
    if path.is_file():
        try:
            loaded = json.loads(path.read_text(encoding="utf-8"))
            if isinstance(loaded, dict):
                raw_data = loaded
        except Exception:
            raw_data = {}

    raw_data["has_custom_image"] = has_image
    if not has_image:
        raw_data["image_version"] = None
        if raw_data.get("background_mode") == "image":
            raw_data["background_mode"] = "default"
    elif not raw_data.get("image_version") and img_path is not None:
        raw_data["image_version"] = str(int(img_path.stat().st_mtime))

    try:
        return AppearanceSettings(**raw_data)
    except Exception:
        return AppearanceSettings(has_custom_image=has_image)


def _save_appearance(request: Request, model: AppearanceSettings) -> AppearanceSettings:
    path = _settings_path(request)
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = path.with_suffix(".tmp")
    tmp_path.write_text(
        model.model_dump_json(indent=2),
        encoding="utf-8",
    )
    tmp_path.replace(path)
    return model


@router.get("", response_model=AppearanceSettings)
async def get_appearance(request: Request) -> AppearanceSettings:
    return _load_appearance(request)


@router.post("", response_model=AppearanceSettings)
async def update_appearance(
    request: Request, body: AppearanceUpdateRequest
) -> AppearanceSettings:
    current = _load_appearance(request)
    bg_dir = _backgrounds_dir(request)
    img_path, _media = _find_custom_image(bg_dir)
    has_image = img_path is not None

    mode = body.background_mode
    if mode == "image" and not has_image:
        mode = "default"

    updated = AppearanceSettings(
        background_mode=mode,
        background_color=body.background_color,
        image_fit=body.image_fit,
        bg_blur=body.bg_blur,
        bg_darken=body.bg_darken,
        bg_brightness=body.bg_brightness,
        glass_opacity=body.glass_opacity,
        glass_blur=body.glass_blur,
        glass_sheen=body.glass_sheen,
        glass_tone=body.glass_tone,
        widget_backdrop="clear",
        ui_text_scale=body.ui_text_scale,
        event_text_scale=body.event_text_scale,
        auto_text_scale=body.auto_text_scale,
        language=body.language,
        has_custom_image=has_image,
        image_version=current.image_version if has_image else None,
        updated_at=_utc_now_iso(),
    )
    return _save_appearance(request, updated)


@router.post("/reset", response_model=AppearanceSettings)
async def reset_appearance(request: Request) -> AppearanceSettings:
    current = _load_appearance(request)
    bg_dir = _backgrounds_dir(request)
    img_path, _media = _find_custom_image(bg_dir)
    has_image = img_path is not None

    defaults = AppearanceSettings(
        has_custom_image=has_image,
        image_version=current.image_version if has_image else None,
        updated_at=_utc_now_iso(),
    )
    return _save_appearance(request, defaults)


@router.post("/background-image", response_model=AppearanceSettings)
async def upload_background_image(
    request: Request, file: UploadFile = File(...)
) -> AppearanceSettings:
    filename = Path(file.filename or "").name
    ext = Path(filename).suffix.lower()
    if ext not in ALLOWED_EXTENSIONS:
        raise HTTPException(
            status_code=400,
            detail="지원하지 않는 이미지 형식입니다. JPG, PNG, WebP만 업로드할 수 있습니다.",
        )

    if file.content_type and file.content_type.lower() not in ALLOWED_MIME_TYPES:
        raise HTTPException(
            status_code=400,
            detail="올바르지 않은 이미지 MIME 타입입니다.",
        )

    chunks: list[bytes] = []
    total_size = 0
    while True:
        chunk = await file.read(1024 * 1024)
        if not chunk:
            break
        total_size += len(chunk)
        if total_size > MAX_IMAGE_BYTES:
            raise HTTPException(
                status_code=413,
                detail="이미지 파일 크기가 20MB 제한을 초과했습니다.",
            )
        chunks.append(chunk)

    data = b"".join(chunks)
    if not data:
        raise HTTPException(status_code=400, detail="빈 파일은 업로드할 수 없습니다.")

    detected_ext = _detect_magic_format(data)
    expected_ext, _media = ALLOWED_EXTENSIONS[ext]
    if detected_ext is None or detected_ext != expected_ext:
        raise HTTPException(
            status_code=400,
            detail="파일 확장자와 실제 이미지 내용이 일치하지 않거나 손상된 이미지입니다.",
        )

    bg_dir = _backgrounds_dir(request).resolve()
    target_path = (bg_dir / f"custom_bg{detected_ext}").resolve()
    if target_path.parent != bg_dir:
        raise HTTPException(status_code=400, detail="유효하지 않은 저장 경로입니다.")

    # Remove previous custom background files with other extensions
    for old_ext in (".jpg", ".png", ".webp"):
        old_file = bg_dir / f"custom_bg{old_ext}"
        if old_file.exists() and old_file.resolve() != target_path:
            old_file.unlink()

    tmp_path = target_path.with_suffix(".upload.tmp")
    tmp_path.write_bytes(data)
    tmp_path.replace(target_path)

    current = _load_appearance(request)
    version_tag = str(int(datetime.now(timezone.utc).timestamp() * 1000))
    updated = AppearanceSettings(
        background_mode="image",
        background_color=current.background_color,
        image_fit=current.image_fit,
        bg_blur=current.bg_blur,
        bg_darken=current.bg_darken,
        bg_brightness=current.bg_brightness,
        glass_opacity=current.glass_opacity,
        glass_blur=current.glass_blur,
        glass_sheen=current.glass_sheen,
        glass_tone=current.glass_tone,
        widget_backdrop="clear",
        ui_text_scale=current.ui_text_scale,
        event_text_scale=current.event_text_scale,
        auto_text_scale=current.auto_text_scale,
        language=current.language,
        has_custom_image=True,
        image_version=version_tag,
        updated_at=_utc_now_iso(),
    )
    return _save_appearance(request, updated)


@router.get("/background-image")
async def get_background_image(request: Request) -> FileResponse:
    bg_dir = _backgrounds_dir(request)
    img_path, media_type = _find_custom_image(bg_dir)
    if img_path is None or media_type is None:
        raise HTTPException(status_code=404, detail="사용자 배경 이미지가 없습니다.")
    return FileResponse(
        path=str(img_path),
        media_type=media_type,
        headers={"Cache-Control": "no-cache, must-revalidate"},
    )
