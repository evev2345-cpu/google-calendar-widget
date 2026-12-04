(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  var now = new Date();
  var state = {
    viewYear: now.getFullYear(),
    viewMonth: now.getMonth() + 1,
    trackingCurrentMonth: true,
    lastKnownTodayIso: DCG.engine.toIsoDate(now),
    lastPayload: null,
    isPaused: false,
    clockTimerId: null,
    syncTimerId: null
  };

  function renderCurrentPayload() {
    if (!state.lastPayload) return;
    var gridData = DCG.engine.buildMonthGrid(
      state.viewYear,
      state.viewMonth,
      DCG.config.weekStart,
      state.lastPayload.events || []
    );
    DCG.renderer.renderGrid(gridData);
    DCG.renderer.renderLegend(state.lastPayload.calendars || []);
    DCG.renderer.renderSyncStatus(state.lastPayload.sync_status);
  }

  function loadViewMonth() {
    DCG.renderer.setSyncingState();
    DCG.appearance.syncFromBackend();
    return DCG.api
      .fetchMonth(state.viewYear, state.viewMonth)
      .then(function (result) {
        state.lastPayload = result.payload;
        renderCurrentPayload();
      })
      .catch(function () {
        if (state.lastPayload) {
          renderCurrentPayload();
        }
      });
  }

  function checkRolloverAndClock() {
    var current = new Date();
    DCG.renderer.renderClock(current);

    var todayIso = DCG.engine.toIsoDate(current);
    if (todayIso !== state.lastKnownTodayIso) {
      state.lastKnownTodayIso = todayIso;
      if (state.trackingCurrentMonth) {
        state.viewYear = current.getFullYear();
        state.viewMonth = current.getMonth() + 1;
      }
      loadViewMonth();
    }
  }

  function startTimers() {
    stopTimers();
    checkRolloverAndClock();
    state.clockTimerId = global.setInterval(checkRolloverAndClock, 1000);
    state.syncTimerId = global.setInterval(function () {
      loadViewMonth();
    }, DCG.config.pollIntervalMs);
  }

  function stopTimers() {
    if (state.clockTimerId !== null) {
      global.clearInterval(state.clockTimerId);
      state.clockTimerId = null;
    }
    if (state.syncTimerId !== null) {
      global.clearInterval(state.syncTimerId);
      state.syncTimerId = null;
    }
  }

  function shiftMonth(delta) {
    var d = new Date(state.viewYear, state.viewMonth - 1 + delta, 1);
    var cur = new Date();
    state.viewYear = d.getFullYear();
    state.viewMonth = d.getMonth() + 1;
    state.trackingCurrentMonth =
      state.viewYear === cur.getFullYear() && state.viewMonth === cur.getMonth() + 1;
    DCG.renderer.closeDayPopover();
    loadViewMonth();
  }

  function jumpToToday() {
    var cur = new Date();
    state.viewYear = cur.getFullYear();
    state.viewMonth = cur.getMonth() + 1;
    state.trackingCurrentMonth = true;
    DCG.renderer.closeDayPopover();
    loadViewMonth();
  }

  function bindControls() {
    var btnPrev = document.getElementById("btn-prev-month");
    var btnNext = document.getElementById("btn-next-month");
    var btnToday = document.getElementById("btn-today");
    var btnSync = document.getElementById("btn-manual-sync");

    if (btnPrev) {
      btnPrev.addEventListener("click", function (e) {
        e.stopPropagation();
        shiftMonth(-1);
      });
    }
    if (btnNext) {
      btnNext.addEventListener("click", function (e) {
        e.stopPropagation();
        shiftMonth(1);
      });
    }
    if (btnToday) {
      btnToday.addEventListener("click", function (e) {
        e.stopPropagation();
        jumpToToday();
      });
    }
    if (btnSync) {
      btnSync.addEventListener("click", function (e) {
        e.stopPropagation();
        DCG.renderer.setSyncingState();
        DCG.appearance.syncFromBackend();
        DCG.api
          .triggerSync(state.viewYear, state.viewMonth)
          .then(function (result) {
            state.lastPayload = result.payload;
            renderCurrentPayload();
          })
          .catch(function () {
            loadViewMonth();
          });
      });
    }

    var btnDesktopMode = document.getElementById("btn-enter-desktop-mode");
    if (btnDesktopMode) {
      btnDesktopMode.addEventListener("click", function (e) {
        e.stopPropagation();
        if (global.pywebview && global.pywebview.api && global.pywebview.api.set_mode) {
          global.pywebview.api.set_mode("desktop");
        }
      });
    }

    global.addEventListener("keydown", function (e) {
      if (e.key === "Escape") {
        DCG.renderer.closeDayPopover();
        DCG.appearance.closeDrawer(true);
      }
    });

    // Widget drag/resize bindings when unlocked via system tray
    var headerEl = document.querySelector(".cal-header");
    var resizeGripEl = document.getElementById("widget-resize-grip");
    if (headerEl) {
      headerEl.addEventListener("mousedown", function (e) {
        if (e.button !== 0) return;
        if (!document.documentElement.classList.contains("is-widget-unlocked")) return;
        if (e.target && e.target.closest("button, a, input, select")) return;
        if (global.pywebview && global.pywebview.api && global.pywebview.api.start_drag) {
          e.preventDefault();
          global.pywebview.api.start_drag();
        }
      });
    }
    if (resizeGripEl) {
      resizeGripEl.addEventListener("mousedown", function (e) {
        if (e.button !== 0) return;
        if (!document.documentElement.classList.contains("is-widget-unlocked")) return;
        if (global.pywebview && global.pywebview.api && global.pywebview.api.start_resize) {
          e.preventDefault();
          e.stopPropagation();
          global.pywebview.api.start_resize();
        }
      });
    }
  }

  DCG.setWidgetUnlocked = function (unlocked) {
    document.documentElement.classList.toggle("is-widget-unlocked", Boolean(unlocked));
    if (DCG.appearance && DCG.appearance.setWidgetUnlockedState) {
      DCG.appearance.setWidgetUnlockedState(unlocked);
    }
  };

  DCG.setWidgetMode = function (mode) {
    var isDesktop = String(mode || "").toLowerCase() === "desktop";
    document.documentElement.classList.toggle("is-desktop-mode", isDesktop);
    if (isDesktop) {
      document.documentElement.classList.remove("is-widget-unlocked");
      if (DCG.renderer && DCG.renderer.closeDayPopover) {
        DCG.renderer.closeDayPopover();
      }
      if (DCG.appearance && DCG.appearance.closeDrawer) {
        DCG.appearance.closeDrawer(true);
      }
    }
  };

  DCG.refreshCalendar = function () {
    loadViewMonth();
  };

  DCG.openSettingsDrawer = function (fromHotspot) {
    if (DCG.appearance && DCG.appearance.openDrawer) {
      DCG.appearance.openDrawer(Boolean(fromHotspot));
    }
  };

  // Wallpaper Engine User Properties & Lifecycle Integration
  global.wallpaperPropertyListener = {
    applyUserProperties: function (properties) {
      var needsGridRerender = false;
      var needsRefetch = false;

      if (properties.bottom_margin !== undefined) {
        var margin = Number(properties.bottom_margin.value);
        if (Number.isFinite(margin)) {
          DCG.config.bottomMarginVh = Math.max(2, Math.min(12, margin));
        }
      }
      if (properties.week_start !== undefined) {
        var ws = Number(properties.week_start.value);
        if (ws === 0 || ws === 1) {
          DCG.config.weekStart = ws;
          needsGridRerender = true;
        }
      }
      if (properties.show_seconds !== undefined) {
        DCG.config.showSeconds = Boolean(properties.show_seconds.value);
        DCG.renderer.renderClock(new Date());
      }
      if (properties.demo_mode !== undefined) {
        DCG.config.demoMode = Boolean(properties.demo_mode.value);
        needsRefetch = true;
      }
      if (properties.backend_port !== undefined) {
        var newPort = DCG.sanitizePort(properties.backend_port.value);
        if (newPort !== DCG.config.port) {
          DCG.config.port = newPort;
          needsRefetch = true;
        }
      }

      DCG.renderer.applyVisualSettings();
      DCG.appearance.applyWallpaperProperties(properties);

      if (needsRefetch) {
        loadViewMonth();
      } else if (needsGridRerender) {
        renderCurrentPayload();
      }
    },

    setPaused: function (isPaused) {
      state.isPaused = Boolean(isPaused);
      if (state.isPaused) {
        stopTimers();
      } else {
        startTimers();
        loadViewMonth();
      }
    }
  };

  document.addEventListener("DOMContentLoaded", function () {
    var searchParams = new URLSearchParams(global.location.search || "");
    if (searchParams.get("widget") === "1") {
      document.documentElement.classList.add("is-widget-mode");
    }
    DCG.appearance.init();
    DCG.renderer.init();
    if (DCG.i18n && DCG.i18n.init) {
      DCG.i18n.onChange(function () {
        DCG.renderer.renderClock(new Date());
        renderCurrentPayload();
        if (DCG.renderer.refreshOpenPopover) {
          DCG.renderer.refreshOpenPopover();
        }
      });
      DCG.i18n.init(DCG.appearance.getLanguageMode());
    }
    bindControls();
    startTimers();
    loadViewMonth();
  });
})(window);
