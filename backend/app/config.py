"""Application configuration with strict 127.0.0.1 loopback binding."""

from __future__ import annotations

from pathlib import Path
import sys
from zoneinfo import ZoneInfo

from pydantic import Field, field_validator
from pydantic_settings import BaseSettings, SettingsConfigDict

if getattr(sys, "frozen", False):
    PROJECT_ROOT = Path(sys.executable).resolve().parent
    BUNDLE_ROOT = Path(getattr(sys, "_MEIPASS", PROJECT_ROOT)).resolve()
else:
    PROJECT_ROOT = Path(__file__).resolve().parents[2]
    BUNDLE_ROOT = PROJECT_ROOT


class Settings(BaseSettings):
    """Runtime settings loaded from environment variables or .env."""

    model_config = SettingsConfigDict(
        env_prefix="DCG_",
        env_file=str(PROJECT_ROOT / ".env"),
        env_file_encoding="utf-8",
        extra="ignore",
    )

    host: str = Field(default="127.0.0.1")
    port: int = Field(default=18420, ge=1, le=65535)
    timezone: str = Field(default="Asia/Seoul")
    sync_interval_seconds: int = Field(default=300, ge=30, le=86400)

    data_dir: Path = Field(default=PROJECT_ROOT / "data")
    log_dir: Path = Field(default=PROJECT_ROOT / "logs")
    client_secret_path: Path = Field(default=PROJECT_ROOT / "data" / "client_secret.json")
    wallpaper_dir: Path = Field(default=BUNDLE_ROOT / "wallpaper")
    templates_dir: Path = Field(default=BUNDLE_ROOT / "backend" / "templates")

    @field_validator("host")
    @classmethod
    def enforce_loopback_only(cls, value: str) -> str:
        cleaned = value.strip()
        if cleaned != "127.0.0.1":
            raise ValueError(
                f"Security policy violation: host must be '127.0.0.1', got '{cleaned}'."
            )
        return cleaned

    @field_validator("timezone")
    @classmethod
    def validate_timezone(cls, value: str) -> str:
        ZoneInfo(value)
        return value

    @field_validator("data_dir", "log_dir", "client_secret_path", "wallpaper_dir", "templates_dir", mode="before")
    @classmethod
    def resolve_relative_paths(cls, value: str | Path) -> Path:
        path = Path(value)
        if not path.is_absolute():
            return (PROJECT_ROOT / path).resolve()
        return path.resolve()

    @property
    def db_path(self) -> Path:
        return self.data_dir / "calendar_cache.db"

    @property
    def token_path(self) -> Path:
        return self.data_dir / "token.dpapi"

    @property
    def redirect_uri(self) -> str:
        return f"http://{self.host}:{self.port}/auth/callback"

    def ensure_runtime_dirs(self) -> None:
        self.data_dir.mkdir(parents=True, exist_ok=True)
        self.log_dir.mkdir(parents=True, exist_ok=True)
