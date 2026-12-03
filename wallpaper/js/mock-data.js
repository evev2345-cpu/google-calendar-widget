(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  function pad2(num) {
    return num < 10 ? "0" + num : String(num);
  }

  function toIsoDate(year, month, day) {
    return year + "-" + pad2(month) + "-" + pad2(day);
  }

  function daysInMonth(year, month) {
    return new Date(year, month, 0).getDate();
  }

  function addDaysIso(year, month, day, delta) {
    var d = new Date(year, month - 1, day + delta);
    return toIsoDate(d.getFullYear(), d.getMonth() + 1, d.getDate());
  }

  DCG.mockData = {
    getMonthPayload: function (year, month) {
      var now = new Date();
      var isCurrentMonth = now.getFullYear() === year && now.getMonth() + 1 === month;
      var maxDay = daysInMonth(year, month);
      var todayDay = isCurrentMonth ? now.getDate() : Math.min(12, maxDay);

      var calendars = [
        { id: "demo-work", summary: "업무", color: "#3b82f6", is_primary: true },
        { id: "demo-personal", summary: "개인", color: "#8b5cf6", is_primary: false },
        { id: "demo-team", summary: "팀 미팅", color: "#06b6d4", is_primary: false },
        { id: "demo-holiday", summary: "기념일", color: "#ec4899", is_primary: false }
      ];

      var events = [];
      var seq = 1;

      function pushEvent(opts) {
        events.push({
          id: "demo-evt-" + seq++,
          calendar_id: opts.calendarId,
          calendar_name: opts.calendarName,
          instance_date: opts.date,
          title: opts.title,
          start_time: opts.allDay ? "" : opts.startTime,
          end_time: opts.allDay ? "" : opts.endTime || "",
          is_all_day: Boolean(opts.allDay),
          is_multi_day: Boolean(opts.multiDay),
          day_index: opts.dayIndex || 1,
          total_days: opts.totalDays || 1,
          color: opts.color,
          location: opts.location || ""
        });
      }

      // Weekly recurring standups (Mon/Wed/Fri)
      for (var d = 1; d <= maxDay; d++) {
        var dow = new Date(year, month - 1, d).getDay();
        var iso = toIsoDate(year, month, d);
        if (dow === 1 || dow === 3 || dow === 5) {
          pushEvent({
            calendarId: "demo-team",
            calendarName: "팀 미팅",
            date: iso,
            title: "데일리 스크럼 (반복)",
            startTime: "09:30",
            endTime: "09:50",
            color: "#06b6d4",
            location: "Google Meet"
          });
        }
      }

      // Multi-day all-day event (3 days anchored near 9th-11th or clamped)
      var sprintStart = Math.min(9, maxDay - 2);
      for (var offset = 0; offset < 3; offset++) {
        pushEvent({
          calendarId: "demo-work",
          calendarName: "업무",
          date: toIsoDate(year, month, sprintStart + offset),
          title: "Q4 아키텍처 집중 스프린트",
          allDay: true,
          multiDay: true,
          dayIndex: offset + 1,
          totalDays: 3,
          color: "#3b82f6"
        });
      }

      // Single all-day anniversary
      pushEvent({
        calendarId: "demo-holiday",
        calendarName: "기념일",
        date: toIsoDate(year, month, Math.min(18, maxDay)),
        title: "팀 창립 기념일",
        allDay: true,
        color: "#ec4899"
      });

      // Busy day (today) with 7 events to verify +N overflow & popover
      var todayIso = toIsoDate(year, month, todayDay);
      var busyEvents = [
        { cal: "demo-holiday", name: "기념일", color: "#ec4899", title: "집중 개발 데이", allDay: true },
        { cal: "demo-work", name: "업무", color: "#3b82f6", title: "디자인 시스템 리뷰", start: "10:30", end: "11:30", loc: "회의실 A" },
        { cal: "demo-team", name: "팀 미팅", color: "#06b6d4", title: "API 스펙 동기화", start: "13:30", end: "14:20", loc: "온라인" },
        { cal: "demo-work", name: "업무", color: "#3b82f6", title: "성능 프로파일링 점검", start: "15:00", end: "16:00" },
        { cal: "demo-personal", name: "개인", color: "#8b5cf6", title: "치과 정기 검진", start: "17:30", end: "18:20", loc: "강남역" },
        { cal: "demo-personal", name: "개인", color: "#8b5cf6", title: "저녁 러닝 5km", start: "19:30", end: "20:30" },
        { cal: "demo-work", name: "업무", color: "#3b82f6", title: "배포 체크리스트 최종 확인", start: "21:15", end: "21:45" }
      ];
      for (var i = 0; i < busyEvents.length; i++) {
        var b = busyEvents[i];
        pushEvent({
          calendarId: b.cal,
          calendarName: b.name,
          date: todayIso,
          title: b.title,
          allDay: Boolean(b.allDay),
          startTime: b.start || "",
          endTime: b.end || "",
          color: b.color,
          location: b.loc || ""
        });
      }

      // Additional scattered sample events across the month
      var samples = [
        { day: 2, cal: "demo-personal", name: "개인", color: "#8b5cf6", title: "독서 모임", start: "20:00", end: "21:30" },
        { day: 5, cal: "demo-work", name: "업무", color: "#3b82f6", title: "주간 성과 리포트 제출", start: "16:00", end: "17:00" },
        { day: 14, cal: "demo-team", name: "팀 미팅", color: "#06b6d4", title: "백엔드 장애 대응 회고", start: "14:00", end: "15:30" },
        { day: 20, cal: "demo-personal", name: "개인", color: "#8b5cf6", title: "부모님 저녁 식사", start: "18:30", end: "20:30" },
        { day: 23, cal: "demo-work", name: "업무", color: "#3b82f6", title: "월간 로드맵 정렬", start: "11:00", end: "12:00" },
        { day: 27, cal: "demo-personal", name: "개인", color: "#8b5cf6", title: "주말 등산", allDay: true }
      ];
      for (var s = 0; s < samples.length; s++) {
        var item = samples[s];
        if (item.day <= maxDay && item.day !== todayDay) {
          pushEvent({
            calendarId: item.cal,
            calendarName: item.name,
            date: toIsoDate(year, month, item.day),
            title: item.title,
            allDay: Boolean(item.allDay),
            startTime: item.start || "",
            endTime: item.end || "",
            color: item.color
          });
        }
      }

      // Sample next-month boundary event visible in trailing cells
      var nextFirst = addDaysIso(year, month, maxDay, 1);
      pushEvent({
        calendarId: "demo-work",
        calendarName: "업무",
        date: nextFirst,
        title: "신규 월간 목표 킥오프",
        startTime: "10:00",
        endTime: "11:00",
        color: "#3b82f6"
      });

      return {
        year: year,
        month: month,
        calendars: calendars,
        events: events,
        sync_status: {
          status: "demo",
          authenticated: false,
          last_success_at: null,
          from_cache: false,
          message: "더미 일정 모드 (백엔드 미연결)"
        }
      };
    }
  };
})(window);
