(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  // Minimal fallback dictionary used only if file:// CEF blocks fetching locales/*.json
  var FALLBACK_BUNDLES = {
    ko: {
      today: "오늘",
      sync: "동기화",
      all_day: "종일",
      all_day_multi: "종일 ({day}/{total}일차)",
      untitled_event: "(제목 없음)",
      no_calendars: "표시할 캘린더 없음",
      no_events: "등록된 일정이 없습니다.",
      last_sync: "마지막 동기화: {time}",
      last_sync_empty: "마지막 동기화: -",
      sync_connected: "Google Calendar 동기화됨",
      sync_syncing: "동기화 중...",
      sync_not_authenticated: "Google 계정 미연결",
      sync_reauth_required: "재인증 필요 (캐시 표시)",
      sync_rate_limited: "API 할당량 대기 · 캐시 유지",
      sync_offline: "오프라인 · 마지막 캐시 표시",
      sync_error: "동기화 오류 · 캐시 유지",
      sync_demo: "더미 일정 모드"
    },
    en: {
      today: "Today",
      sync: "Sync",
      all_day: "All day",
      all_day_multi: "All day ({day}/{total})",
      untitled_event: "(No title)",
      no_calendars: "No calendars selected",
      no_events: "No events scheduled.",
      last_sync: "Last sync: {time}",
      last_sync_empty: "Last sync: -",
      sync_connected: "Google Calendar synced",
      sync_syncing: "Syncing...",
      sync_not_authenticated: "Google not connected",
      sync_reauth_required: "Re-auth required (cached)",
      sync_rate_limited: "Rate limited · showing cache",
      sync_offline: "Offline · showing cache",
      sync_error: "Sync error · showing cache",
      sync_demo: "Demo schedule mode"
    }
  };

  var bundles = {
    ko: Object.assign({}, FALLBACK_BUNDLES.ko),
    en: Object.assign({}, FALLBACK_BUNDLES.en)
  };
  var mode = "auto"; // "auto" | "ko" | "en"
  var activeLang = "en";
  var listeners = [];
  var loadedPromise = null;

  function detectSystemLang() {
    var langs = (global.navigator && global.navigator.languages) || [];
    var primary = (langs[0] || (global.navigator && global.navigator.language) || "en").toLowerCase();
    return primary.indexOf("ko") === 0 ? "ko" : "en";
  }

  function resolveLang(nextMode) {
    if (nextMode === "ko" || nextMode === "en") {
      return nextMode;
    }
    return detectSystemLang();
  }

  function getLocaleTag() {
    return activeLang === "ko" ? "ko-KR" : "en-US";
  }

  function interpolate(str, vars) {
    if (!vars) return str;
    return String(str).replace(/\{(\w+)\}/g, function (_m, key) {
      return vars[key] !== undefined && vars[key] !== null ? String(vars[key]) : "";
    });
  }

  function t(key, vars) {
    var dict = bundles[activeLang] || bundles.en;
    var val = dict[key];
    if (val === undefined) {
      val = bundles.en[key];
    }
    if (val === undefined) {
      val = key;
    }
    return interpolate(val, vars);
  }

  function applyDomTranslations(rootEl) {
    var scope = rootEl || document;
    var nodes = scope.querySelectorAll("[data-i18n]");
    for (var i = 0; i < nodes.length; i++) {
      var el = nodes[i];
      var key = el.getAttribute("data-i18n");
      if (key) {
        el.textContent = t(key);
      }
    }
    var titled = scope.querySelectorAll("[data-i18n-title]");
    for (var j = 0; j < titled.length; j++) {
      var tel = titled[j];
      var tkey = tel.getAttribute("data-i18n-title");
      if (tkey) {
        tel.setAttribute("title", t(tkey));
      }
    }
    var arias = scope.querySelectorAll("[data-i18n-aria]");
    for (var k = 0; k < arias.length; k++) {
      var ael = arias[k];
      var akey = ael.getAttribute("data-i18n-aria");
      if (akey) {
        ael.setAttribute("aria-label", t(akey));
      }
    }
  }

  function notifyListeners() {
    for (var i = 0; i < listeners.length; i++) {
      try {
        listeners[i](activeLang, mode);
      } catch (_err) {
        // Ignore individual listener errors
      }
    }
  }

  function loadBundle(lang) {
    var url = "locales/" + lang + ".json";
    return global
      .fetch(url, { method: "GET" })
      .then(function (res) {
        if (!res.ok) throw new Error("HTTP " + res.status);
        return res.json();
      })
      .then(function (json) {
        if (json && typeof json === "object") {
          bundles[lang] = Object.assign({}, FALLBACK_BUNDLES[lang], json);
        }
      })
      .catch(function () {
        // Keep fallback bundle under file:// CEF restrictions
      });
  }

  function init(initialMode) {
    mode = initialMode === "ko" || initialMode === "en" ? initialMode : "auto";
    activeLang = resolveLang(mode);
    document.documentElement.lang = activeLang;

    if (!loadedPromise) {
      loadedPromise = Promise.all([loadBundle("ko"), loadBundle("en")]).then(function () {
        applyDomTranslations(document);
        notifyListeners();
      });
    } else {
      applyDomTranslations(document);
    }
    return loadedPromise;
  }

  function setLanguage(nextMode) {
    var normalized = nextMode === "ko" || nextMode === "en" ? nextMode : "auto";
    var nextLang = resolveLang(normalized);
    var changed = normalized !== mode || nextLang !== activeLang;
    mode = normalized;
    activeLang = nextLang;
    document.documentElement.lang = activeLang;
    applyDomTranslations(document);
    if (changed) {
      notifyListeners();
    }
  }

  function formatMonthTitle(year, month) {
    var d = new Date(year, month - 1, 1);
    try {
      return new Intl.DateTimeFormat(getLocaleTag(), {
        year: "numeric",
        month: "long"
      }).format(d);
    } catch (_err) {
      return year + "-" + month;
    }
  }

  function formatWeekdayShort(dayOfWeek) {
    // 2026-11-29 is a Sunday (dayOfWeek = 0)
    var refDate = new Date(2026, 10, 29 + (dayOfWeek % 7));
    try {
      return new Intl.DateTimeFormat(getLocaleTag(), { weekday: "short" }).format(refDate);
    } catch (_err) {
      return String(dayOfWeek);
    }
  }

  function formatLiveDate(date) {
    try {
      if (activeLang === "ko") {
        var y = date.getFullYear();
        var m = date.getMonth() + 1;
        var d = date.getDate();
        var mm = m < 10 ? "0" + m : String(m);
        var dd = d < 10 ? "0" + d : String(d);
        var wd = formatWeekdayShort(date.getDay());
        return y + ". " + mm + ". " + dd + " (" + wd + ")";
      }
      return new Intl.DateTimeFormat("en-US", {
        weekday: "short",
        month: "short",
        day: "numeric",
        year: "numeric"
      }).format(date);
    } catch (_err) {
      return date.toDateString();
    }
  }

  function formatPopoverDate(year, month, day) {
    var date = new Date(year, month - 1, day);
    try {
      return new Intl.DateTimeFormat(getLocaleTag(), {
        year: "numeric",
        month: "long",
        day: "numeric",
        weekday: activeLang === "ko" ? "short" : "long"
      }).format(date);
    } catch (_err) {
      return year + "-" + month + "-" + day;
    }
  }

  function formatClock(date, showSeconds) {
    try {
      return new Intl.DateTimeFormat(getLocaleTag(), {
        hour: "2-digit",
        minute: "2-digit",
        second: showSeconds ? "2-digit" : undefined,
        hour12: false
      }).format(date);
    } catch (_err) {
      var hh = String(date.getHours()).padStart(2, "0");
      var mm = String(date.getMinutes()).padStart(2, "0");
      var ss = String(date.getSeconds()).padStart(2, "0");
      return showSeconds ? hh + ":" + mm + ":" + ss : hh + ":" + mm;
    }
  }

  function formatLastSync(isoString) {
    if (!isoString) {
      return t("last_sync_empty");
    }
    var parsed = new Date(isoString);
    if (isNaN(parsed.getTime())) {
      return t("last_sync_empty");
    }
    try {
      var formatted = new Intl.DateTimeFormat(getLocaleTag(), {
        month: activeLang === "ko" ? "2-digit" : "short",
        day: activeLang === "ko" ? "2-digit" : "numeric",
        hour: "2-digit",
        minute: "2-digit",
        hour12: false
      }).format(parsed);
      return t("last_sync", { time: formatted });
    } catch (_err) {
      return t("last_sync_empty");
    }
  }

  DCG.i18n = {
    init: init,
    setLanguage: setLanguage,
    getLanguageMode: function () {
      return mode;
    },
    getActiveLanguage: function () {
      return activeLang;
    },
    getLocaleTag: getLocaleTag,
    t: t,
    applyDomTranslations: applyDomTranslations,
    onChange: function (fn) {
      if (typeof fn === "function") {
        listeners.push(fn);
      }
    },
    formatMonthTitle: formatMonthTitle,
    formatWeekdayShort: formatWeekdayShort,
    formatLiveDate: formatLiveDate,
    formatPopoverDate: formatPopoverDate,
    formatClock: formatClock,
    formatLastSync: formatLastSync
  };
})(window);
