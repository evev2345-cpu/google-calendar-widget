from __future__ import annotations

from datetime import date

from app.event_normalizer import normalize_google_events


def test_all_day_exclusive_end_date_adjusted():
    raw = [
        {
            "id": "all-day-1",
            "status": "confirmed",
            "summary": "겨울 워크숍",
            "start": {"date": "2026-12-04"},
            "end": {"date": "2026-12-07"},  # exclusive -> Dec 4, 5, 6
        }
    ]
    out = normalize_google_events(
        raw,
        calendar_id="primary",
        calendar_color="#3b82f6",
        event_colors={"1": "#7986cb"},
        tz_name="Asia/Seoul",
        range_start=date(2026, 12, 1),
        range_end=date(2026, 12, 31),
    )
    assert [e["instance_date"] for e in out] == [
        "2026-12-04",
        "2026-12-05",
        "2026-12-06",
    ]
    assert all(e["is_all_day"] and e["is_multi_day"] for e in out)
    assert [e["day_index"] for e in out] == [1, 2, 3]
    assert all(e["total_days"] == 3 for e in out)


def test_timed_utc_converted_to_asia_seoul():
    raw = [
        {
            "id": "timed-utc-1",
            "status": "confirmed",
            "summary": "글로벌 미팅",
            "colorId": "2",
            "start": {"dateTime": "2026-12-04T01:30:00Z"},  # 10:30 KST
            "end": {"dateTime": "2026-12-04T02:45:00Z"},    # 11:45 KST
        }
    ]
    out = normalize_google_events(
        raw,
        calendar_id="work",
        calendar_color="#3b82f6",
        event_colors={"2": "#33b679"},
        tz_name="Asia/Seoul",
        range_start=date(2026, 12, 1),
        range_end=date(2026, 12, 31),
    )
    assert len(out) == 1
    assert out[0]["instance_date"] == "2026-12-04"
    assert out[0]["start_time"] == "10:30"
    assert out[0]["end_time"] == "11:45"
    assert out[0]["color"] == "#33b679"
    assert out[0]["is_all_day"] is False


def test_timed_overnight_and_midnight_boundary():
    raw = [
        {
            "id": "overnight",
            "status": "confirmed",
            "summary": "야간 배포",
            "start": {"dateTime": "2026-12-10T22:00:00+09:00"},
            "end": {"dateTime": "2026-12-11T02:00:00+09:00"},
        },
        {
            "id": "exact-midnight",
            "status": "confirmed",
            "summary": "자정 종료 작업",
            "start": {"dateTime": "2026-12-12T21:00:00+09:00"},
            "end": {"dateTime": "2026-12-13T00:00:00+09:00"},
        },
    ]
    out = normalize_google_events(
        raw,
        calendar_id="work",
        calendar_color="#8b5cf6",
        event_colors=None,
        tz_name="Asia/Seoul",
        range_start=date(2026, 12, 1),
        range_end=date(2026, 12, 31),
    )
    overnight_rows = [e for e in out if e["id"] == "overnight"]
    assert [e["instance_date"] for e in overnight_rows] == ["2026-12-10", "2026-12-11"]
    assert overnight_rows[0]["start_time"] == "22:00"
    assert overnight_rows[1]["start_time"] == "00:00"
    assert overnight_rows[1]["end_time"] == "02:00"

    midnight_rows = [e for e in out if e["id"] == "exact-midnight"]
    assert len(midnight_rows) == 1
    assert midnight_rows[0]["instance_date"] == "2026-12-12"
    assert midnight_rows[0]["end_time"] == "24:00"


def test_cancelled_events_skipped_and_recurring_instances_kept():
    raw = [
        {
            "id": "rec_20261204",
            "recurringEventId": "rec",
            "status": "confirmed",
            "summary": "데일리 스탠드업",
            "start": {"dateTime": "2026-12-04T09:30:00+09:00"},
            "end": {"dateTime": "2026-12-04T09:45:00+09:00"},
        },
        {
            "id": "rec_20261205",
            "recurringEventId": "rec",
            "status": "cancelled",
            "summary": "데일리 스탠드업",
            "start": {"dateTime": "2026-12-05T09:30:00+09:00"},
            "end": {"dateTime": "2026-12-05T09:45:00+09:00"},
        },
        {
            "id": "rec_20261207",
            "recurringEventId": "rec",
            "status": "confirmed",
            "summary": "데일리 스탠드업",
            "start": {"dateTime": "2026-12-07T09:30:00+09:00"},
            "end": {"dateTime": "2026-12-07T09:45:00+09:00"},
        },
    ]
    out = normalize_google_events(
        raw,
        calendar_id="team",
        calendar_color="#06b6d4",
        event_colors=None,
        tz_name="Asia/Seoul",
        range_start=date(2026, 12, 1),
        range_end=date(2026, 12, 31),
    )
    assert [e["instance_date"] for e in out] == ["2026-12-04", "2026-12-07"]
