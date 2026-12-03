"""Normalize Google Calendar events into local-date cell instances."""

from __future__ import annotations

from datetime import date, datetime, time, timedelta
from typing import Any
from zoneinfo import ZoneInfo


def _parse_iso_datetime(value: str, local_tz: ZoneInfo) -> datetime:
    normalized = value.strip()
    if normalized.endswith("Z"):
        normalized = normalized[:-1] + "+00:00"
    dt = datetime.fromisoformat(normalized)
    if dt.tzinfo is None:
        return dt.replace(tzinfo=local_tz)
    return dt.astimezone(local_tz)


def _resolve_event_color(
    raw_event: dict[str, Any],
    calendar_color: str,
    event_colors: dict[str, str] | None,
) -> str:
    color_id = raw_event.get("colorId")
    if color_id and event_colors and str(color_id) in event_colors:
        return event_colors[str(color_id)]
    return calendar_color or "#3b82f6"


def normalize_google_events(
    raw_events: list[dict[str, Any]],
    *,
    calendar_id: str,
    calendar_color: str,
    event_colors: dict[str, str] | None,
    tz_name: str,
    range_start: date,
    range_end: date,
) -> list[dict[str, Any]]:
    """Expand Google Calendar events (all-day, timed, multi-day, recurring instances)
    into daily records clipped to [range_start, range_end].
    """
    local_tz = ZoneInfo(tz_name)
    normalized: list[dict[str, Any]] = []

    for raw in raw_events:
        if raw.get("status") == "cancelled":
            continue

        event_id = raw.get("id")
        if not event_id:
            continue

        start_obj = raw.get("start") or {}
        end_obj = raw.get("end") or {}
        title = (raw.get("summary") or "").strip() or "(제목 없음)"
        location = (raw.get("location") or "").strip()
        description = (raw.get("description") or "").strip()
        color = _resolve_event_color(raw, calendar_color, event_colors)

        # Case 1: All-day event (Google end.date is exclusive)
        if "date" in start_obj:
            start_d = date.fromisoformat(start_obj["date"])
            end_str = end_obj.get("date")
            if end_str:
                inclusive_end = date.fromisoformat(end_str) - timedelta(days=1)
                if inclusive_end < start_d:
                    inclusive_end = start_d
            else:
                inclusive_end = start_d

            total_days = (inclusive_end - start_d).days + 1
            is_multi_day = total_days > 1

            cur = max(start_d, range_start)
            stop = min(inclusive_end, range_end)
            while cur <= stop:
                day_index = (cur - start_d).days + 1
                normalized.append(
                    {
                        "id": str(event_id),
                        "calendar_id": calendar_id,
                        "instance_date": cur.isoformat(),
                        "title": title,
                        "start_time": "",
                        "end_time": "",
                        "start_iso": start_d.isoformat(),
                        "end_iso": inclusive_end.isoformat(),
                        "is_all_day": True,
                        "is_multi_day": is_multi_day,
                        "day_index": day_index,
                        "total_days": total_days,
                        "color": color,
                        "location": location,
                        "description": description,
                    }
                )
                cur += timedelta(days=1)
            continue

        # Case 2: Timed event (start.dateTime / end.dateTime)
        start_dt_str = start_obj.get("dateTime")
        if not start_dt_str:
            continue

        start_dt = _parse_iso_datetime(start_dt_str, local_tz)
        end_dt_str = end_obj.get("dateTime")
        end_dt = _parse_iso_datetime(end_dt_str, local_tz) if end_dt_str else start_dt
        if end_dt < start_dt:
            end_dt = start_dt

        start_d = start_dt.date()
        # If event ends cleanly at 00:00:00 of a later day, the end belongs to previous day
        if end_dt > start_dt and end_dt.timetz().replace(tzinfo=None) == time(0, 0, 0):
            inclusive_end = (end_dt - timedelta(days=1)).date()
        else:
            inclusive_end = end_dt.date()

        if inclusive_end < start_d:
            inclusive_end = start_d

        total_days = (inclusive_end - start_d).days + 1
        is_multi_day = total_days > 1

        cur = max(start_d, range_start)
        stop = min(inclusive_end, range_end)
        while cur <= stop:
            day_index = (cur - start_d).days + 1
            if cur == start_d:
                day_start_time = start_dt.strftime("%H:%M")
            else:
                day_start_time = "00:00"

            if cur == inclusive_end:
                if (
                    end_dt > start_dt
                    and end_dt.timetz().replace(tzinfo=None) == time(0, 0, 0)
                ):
                    day_end_time = "24:00"
                else:
                    day_end_time = end_dt.strftime("%H:%M")
            else:
                day_end_time = "23:59"

            normalized.append(
                {
                    "id": str(event_id),
                    "calendar_id": calendar_id,
                    "instance_date": cur.isoformat(),
                    "title": title,
                    "start_time": day_start_time,
                    "end_time": day_end_time,
                    "start_iso": start_dt.isoformat(),
                    "end_iso": end_dt.isoformat(),
                    "is_all_day": False,
                    "is_multi_day": is_multi_day,
                    "day_index": day_index,
                    "total_days": total_days,
                    "color": color,
                    "location": location,
                    "description": description,
                }
            )
            cur += timedelta(days=1)

    return normalized
