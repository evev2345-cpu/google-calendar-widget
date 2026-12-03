(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  var WEEKDAY_LABELS_KO = ["일", "월", "화", "수", "목", "금", "토"];
  var MONTH_NAMES_EN = [
    "JANUARY", "FEBRUARY", "MARCH", "APRIL", "MAY", "JUNE",
    "JULY", "AUGUST", "SEPTEMBER", "OCTOBER", "NOVEMBER", "DECEMBER"
  ];

  function pad2(n) {
    return n < 10 ? "0" + n : String(n);
  }

  function toIsoDate(date) {
    return date.getFullYear() + "-" + pad2(date.getMonth() + 1) + "-" + pad2(date.getDate());
  }

  function getWeekdayHeaders(weekStart) {
    var headers = [];
    for (var i = 0; i < 7; i++) {
      var idx = (weekStart + i) % 7;
      var label =
        DCG.i18n && DCG.i18n.formatWeekdayShort
          ? DCG.i18n.formatWeekdayShort(idx)
          : WEEKDAY_LABELS_KO[idx];
      headers.push({
        dayOfWeek: idx,
        label: label,
        isSun: idx === 0,
        isSat: idx === 6
      });
    }
    return headers;
  }

  function sortDayEvents(list) {
    var locale = (DCG.i18n && DCG.i18n.getLocaleTag && DCG.i18n.getLocaleTag()) || "ko-KR";
    return list.slice().sort(function (a, b) {
      if (Boolean(a.is_all_day) !== Boolean(b.is_all_day)) {
        return a.is_all_day ? -1 : 1;
      }
      var ta = a.start_time || "00:00";
      var tb = b.start_time || "00:00";
      if (ta !== tb) {
        return ta < tb ? -1 : 1;
      }
      return String(a.title || "").localeCompare(String(b.title || ""), locale);
    });
  }

  function groupEventsByDate(events) {
    var map = Object.create(null);
    if (!Array.isArray(events)) {
      return map;
    }
    for (var i = 0; i < events.length; i++) {
      var evt = events[i];
      if (!evt || !evt.instance_date) continue;
      if (!map[evt.instance_date]) {
        map[evt.instance_date] = [];
      }
      map[evt.instance_date].push(evt);
    }
    var keys = Object.keys(map);
    for (var k = 0; k < keys.length; k++) {
      map[keys[k]] = sortDayEvents(map[keys[k]]);
    }
    return map;
  }

  function buildMonthGrid(year, month, weekStart, events) {
    var firstOfMonth = new Date(year, month - 1, 1);
    var firstDow = firstOfMonth.getDay();
    var leadingDays = (firstDow - weekStart + 7) % 7;
    var daysInMonth = new Date(year, month, 0).getDate();
    var totalCells = leadingDays + daysInMonth > 35 ? 42 : 35;
    var rows = totalCells / 7;

    var gridStart = new Date(year, month - 1, 1 - leadingDays);
    var todayIso = toIsoDate(new Date());
    var eventsMap = groupEventsByDate(events);

    var cells = [];
    for (var i = 0; i < totalCells; i++) {
      var cellDate = new Date(gridStart.getFullYear(), gridStart.getMonth(), gridStart.getDate() + i);
      var iso = toIsoDate(cellDate);
      var dow = cellDate.getDay();
      var inMonth = cellDate.getFullYear() === year && cellDate.getMonth() + 1 === month;

      cells.push({
        iso: iso,
        year: cellDate.getFullYear(),
        month: cellDate.getMonth() + 1,
        day: cellDate.getDate(),
        dayOfWeek: dow,
        isSun: dow === 0,
        isSat: dow === 6,
        isCurrentMonth: inMonth,
        isToday: iso === todayIso,
        events: eventsMap[iso] || []
      });
    }

    var monthTitle =
      DCG.i18n && DCG.i18n.formatMonthTitle
        ? DCG.i18n.formatMonthTitle(year, month)
        : year + "년 " + month + "월";

    return {
      year: year,
      month: month,
      monthTitle: monthTitle,
      monthTitleKo: year + "년 " + month + "월",
      monthSubtitleEn: MONTH_NAMES_EN[month - 1] + " " + year,
      rows: rows,
      headers: getWeekdayHeaders(weekStart),
      cells: cells
    };
  }

  DCG.engine = {
    pad2: pad2,
    toIsoDate: toIsoDate,
    buildMonthGrid: buildMonthGrid,
    WEEKDAY_LABELS_KO: WEEKDAY_LABELS_KO
  };
})(window);
