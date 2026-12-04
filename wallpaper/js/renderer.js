(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  var dom = {};
  var resizeObserver = null;
  var currentGrid = null;
  var openPopoverCell = null;
  var availableCalendars = [];
  var lastCapacity = 3;
  var metricProbeEl = null;

  function tr(key, vars) {
    return DCG.i18n && DCG.i18n.t ? DCG.i18n.t(key, vars) : key;
  }

  function cacheDom() {
    dom.monthTitle = document.getElementById("month-title");
    dom.weekdayRow = document.getElementById("weekday-row");
    dom.calendarGrid = document.getElementById("calendar-grid");
    dom.legendList = document.getElementById("calendar-legend");
    dom.syncPill = document.getElementById("sync-pill");
    dom.syncLabel = document.getElementById("sync-status-label");
    dom.lastSyncText = document.getElementById("last-sync-text");
    dom.setupHint = document.getElementById("setup-hint");
    dom.liveClock = document.getElementById("live-clock");
    dom.liveDate = document.getElementById("live-date");
    dom.popoverBackdrop = document.getElementById("day-popover-backdrop");
    dom.popoverTitle = document.getElementById("popover-title");
    dom.popoverEvents = document.getElementById("popover-events");
    dom.popoverStatus = document.getElementById("popover-status");
    dom.popoverAddForm = document.getElementById("popover-add-form");
    dom.btnToggleAddEvent = document.getElementById("btn-toggle-add-event");
    dom.btnCancelAddEvent = document.getElementById("btn-cancel-add-event");
    dom.evtTitleInput = document.getElementById("evt-title-input");
    dom.evtAllDayInput = document.getElementById("evt-allday-input");
    dom.evtTimeInputs = document.getElementById("evt-time-inputs");
    dom.evtStartInput = document.getElementById("evt-start-input");
    dom.evtEndInput = document.getElementById("evt-end-input");
    dom.evtCalendarSelect = document.getElementById("evt-calendar-select");
  }

  function applyVisualSettings() {
    var root = document.documentElement;
    root.style.setProperty("--bottom-margin", DCG.config.bottomMarginVh + "vh");
  }

  function formatLastSync(isoString) {
    if (DCG.i18n && DCG.i18n.formatLastSync) {
      return DCG.i18n.formatLastSync(isoString);
    }
    if (!isoString) {
      return tr("last_sync_empty");
    }
    return tr("last_sync_empty");
  }

  function renderClock(now) {
    if (DCG.i18n && DCG.i18n.formatClock) {
      dom.liveClock.textContent = DCG.i18n.formatClock(now, DCG.config.showSeconds);
    } else {
      var pad = DCG.engine.pad2;
      var hh = pad(now.getHours());
      var mm = pad(now.getMinutes());
      var ss = pad(now.getSeconds());
      dom.liveClock.textContent = DCG.config.showSeconds ? hh + ":" + mm + ":" + ss : hh + ":" + mm;
    }

    if (DCG.i18n && DCG.i18n.formatLiveDate) {
      dom.liveDate.textContent = DCG.i18n.formatLiveDate(now);
    } else {
      var pad2 = DCG.engine.pad2;
      var dowLabel = DCG.engine.WEEKDAY_LABELS_KO[now.getDay()];
      dom.liveDate.textContent =
        now.getFullYear() + ". " + pad2(now.getMonth() + 1) + ". " + pad2(now.getDate()) + " (" + dowLabel + ")";
    }
  }

  function mapSyncVisual(syncStatus) {
    var raw = (syncStatus && syncStatus.status) || "demo";
    var pillState = "demo";
    var label = tr("sync_demo");
    var hint = "";

    if (raw === "connected" || raw === "ok") {
      pillState = "connected";
      label = tr("sync_connected");
    } else if (raw === "syncing") {
      pillState = "syncing";
      label = tr("sync_syncing");
    } else if (raw === "not_authenticated") {
      pillState = "offline";
      label = tr("sync_not_authenticated");
      hint = tr("setup_hint_connect", { base: DCG.getApiBase() });
    } else if (raw === "reauth_required" || raw === "reauth") {
      pillState = "reauth";
      label = tr("sync_reauth_required");
      hint = tr("setup_hint_reauth", { base: DCG.getApiBase() });
    } else if (raw === "rate_limited") {
      pillState = "cached";
      label = tr("sync_rate_limited");
    } else if (raw === "offline" || raw === "offline_cache" || raw === "local_cache") {
      pillState = "offline";
      label = raw === "local_cache" ? tr("sync_offline_browser") : tr("sync_offline");
    } else if (raw === "error") {
      pillState = "error";
      label = tr("sync_error");
    } else if (raw === "demo") {
      pillState = "demo";
      label = tr("sync_demo");
    }

    return { pillState: pillState, label: label, hint: hint };
  }

  function renderSyncStatus(syncStatus) {
    var mapped = mapSyncVisual(syncStatus);
    dom.syncPill.setAttribute("data-state", mapped.pillState);
    dom.syncLabel.textContent = mapped.label;
    dom.setupHint.textContent = mapped.hint;
    dom.lastSyncText.textContent = formatLastSync(syncStatus && syncStatus.last_success_at);
  }

  function setSyncingState() {
    dom.syncPill.setAttribute("data-state", "syncing");
    dom.syncLabel.textContent = tr("sync_syncing");
  }

  function renderLegend(calendars) {
    availableCalendars = Array.isArray(calendars) ? calendars.slice() : [];
    dom.legendList.innerHTML = "";
    if (!Array.isArray(calendars) || calendars.length === 0) {
      var empty = document.createElement("span");
      empty.className = "last-sync-text";
      empty.textContent = tr("no_calendars");
      dom.legendList.appendChild(empty);
      return;
    }

    for (var i = 0; i < calendars.length; i++) {
      var cal = calendars[i];
      var chip = document.createElement("div");
      chip.className = "legend-item";

      var dot = document.createElement("span");
      dot.className = "legend-dot";
      dot.style.backgroundColor = cal.color || cal.background_color || "#3b82f6";

      var name = document.createElement("span");
      name.textContent = cal.summary || "Calendar";

      chip.appendChild(dot);
      chip.appendChild(name);
      dom.legendList.appendChild(chip);
    }
  }

  function measureRowMetrics() {
    if (!metricProbeEl) {
      metricProbeEl = document.createElement("div");
      metricProbeEl.style.cssText =
        "position:fixed;left:-9999px;top:-9999px;visibility:hidden;pointer-events:none;" +
        "height:var(--event-row-h);margin-top:var(--event-gap);";
      document.body.appendChild(metricProbeEl);
    }
    var cs = global.getComputedStyle(metricProbeEl);
    var rowH = parseFloat(cs.height);
    var gap = parseFloat(cs.marginTop);
    return {
      rowHeightPx: Number.isFinite(rowH) && rowH >= 12 ? rowH : 24,
      gapPx: Number.isFinite(gap) && gap >= 0 ? gap : 4
    };
  }

  function computeSlotCapacity(eventsContainer) {
    if (!eventsContainer) {
      return lastCapacity;
    }
    var containerHeight = eventsContainer.clientHeight;
    if (!containerHeight || containerHeight <= 0) {
      return lastCapacity;
    }

    var metrics = measureRowMetrics();
    var rowHeightPx = metrics.rowHeightPx;
    var gapPx = metrics.gapPx;

    var capacity = Math.floor((containerHeight + gapPx) / (rowHeightPx + gapPx));
    lastCapacity = Math.max(1, capacity);
    return lastCapacity;
  }

  function createEventRow(evt, options) {
    var opts = options || {};
    var wrapped = Boolean(opts.wrapped);
    var maxLines = opts.maxLines || 3;

    var row = document.createElement("div");
    row.className =
      "event-item" +
      (evt.is_all_day ? " is-all-day" : "") +
      (wrapped ? " is-wrapped" : "");
    row.style.setProperty("--event-color", evt.color || "#3b82f6");
    if (wrapped) {
      row.style.setProperty("--event-max-lines", String(maxLines));
    }

    if (evt.is_all_day) {
      var tag = document.createElement("span");
      tag.className = "event-allday-tag";
      tag.textContent = evt.is_multi_day ? evt.day_index + "/" + evt.total_days : tr("all_day");
      row.appendChild(tag);
    } else if (evt.start_time) {
      var timeEl = document.createElement("span");
      timeEl.className = "event-time";
      timeEl.textContent = evt.start_time;
      row.appendChild(timeEl);
    }

    var titleEl = document.createElement("span");
    titleEl.className = "event-title";
    titleEl.textContent = evt.title || tr("untitled_event");
    row.appendChild(titleEl);

    return row;
  }

  function renderEventsPass(eventsContainer, events, options) {
    eventsContainer.innerHTML = "";
    for (var i = 0; i < events.length; i++) {
      eventsContainer.appendChild(createEventRow(events[i], options));
    }
  }

  function populateCellEvents(eventsContainer, events, cell, capacity) {
    eventsContainer.innerHTML = "";
    if (!events || events.length === 0) {
      return;
    }

    if (events.length <= capacity) {
      var preferredLines = events.length === 1 ? 5 : events.length === 2 ? 3 : 2;
      var lineCandidates = [];
      for (var l = preferredLines; l >= 2; l--) {
        lineCandidates.push(l);
      }

      var fitted = false;
      for (var c = 0; c < lineCandidates.length; c++) {
        renderEventsPass(eventsContainer, events, {
          wrapped: true,
          maxLines: lineCandidates[c]
        });
        if (eventsContainer.clientHeight <= 0 || eventsContainer.scrollHeight <= eventsContainer.clientHeight + 1) {
          fitted = true;
          break;
        }
      }

      if (!fitted) {
        renderEventsPass(eventsContainer, events, { wrapped: false });
      }
      return;
    }

    var visibleCount = Math.max(0, capacity - 1);
    for (var j = 0; j < visibleCount; j++) {
      eventsContainer.appendChild(createEventRow(events[j], { wrapped: false }));
    }

    var remaining = events.length - visibleCount;
    var moreBtn = document.createElement("button");
    moreBtn.type = "button";
    moreBtn.className = "event-more-badge";
    moreBtn.textContent = "+" + remaining;
    moreBtn.addEventListener("click", function (e) {
      e.stopPropagation();
      openDayPopover(cell);
    });
    eventsContainer.appendChild(moreBtn);
  }

  function populateCalendarSelect() {
    if (!dom.evtCalendarSelect) return;
    dom.evtCalendarSelect.innerHTML = "";
    var list = availableCalendars.filter(function (c) {
      return c && c.id && String(c.id).indexOf("holiday@group.v.calendar.google.com") === -1;
    });
    if (list.length === 0) {
      list = availableCalendars.slice();
    }
    for (var i = 0; i < list.length; i++) {
      var opt = document.createElement("option");
      opt.value = list[i].id;
      opt.textContent = list[i].summary || list[i].id;
      if (list[i].is_primary) {
        opt.selected = true;
      }
      dom.evtCalendarSelect.appendChild(opt);
    }
  }

  function formatApiError(err) {
    var msg = (err && err.message) || "";
    if (msg === "scope_upgrade_required") {
      return tr("event_scope_upgrade");
    }
    return tr("event_error", { err: msg || "error" });
  }

  function openDayPopover(cell) {
    openPopoverCell = cell;
    if (DCG.i18n && DCG.i18n.formatPopoverDate) {
      dom.popoverTitle.textContent = DCG.i18n.formatPopoverDate(cell.year, cell.month, cell.day);
    } else {
      var dow = DCG.engine.WEEKDAY_LABELS_KO[cell.dayOfWeek];
      dom.popoverTitle.textContent =
        cell.year + "년 " + cell.month + "월 " + cell.day + "일 (" + dow + ")";
    }
    if (dom.popoverStatus) {
      dom.popoverStatus.textContent = "";
    }
    if (dom.popoverAddForm) {
      dom.popoverAddForm.classList.add("is-hidden");
    }
    if (dom.evtTitleInput) {
      dom.evtTitleInput.value = "";
      dom.evtTitleInput.placeholder = tr("event_title_placeholder");
    }
    populateCalendarSelect();
    dom.popoverEvents.innerHTML = "";

    if (!cell.events || cell.events.length === 0) {
      var empty = document.createElement("div");
      empty.className = "popover-empty";
      empty.textContent = tr("no_events");
      dom.popoverEvents.appendChild(empty);
    } else {
      for (var i = 0; i < cell.events.length; i++) {
        (function (evt) {
          var card = document.createElement("div");
          card.className = "popover-event-card";
          card.style.setProperty("--event-color", evt.color || "#3b82f6");

          var top = document.createElement("div");
          top.className = "popover-event-top";

          var title = document.createElement("span");
          title.className = "popover-event-title";
          title.textContent = evt.title || tr("untitled_event");

          var right = document.createElement("div");
          right.className = "popover-event-right";

          var time = document.createElement("span");
          time.className = "popover-event-time";
          if (evt.is_all_day) {
            time.textContent = evt.is_multi_day
              ? tr("all_day_multi", { day: evt.day_index, total: evt.total_days })
              : tr("all_day");
          } else {
            time.textContent = evt.end_time ? evt.start_time + " - " + evt.end_time : evt.start_time || "";
          }
          right.appendChild(time);

          if (evt.id && evt.calendar_id && String(evt.calendar_id).indexOf("holiday@group.v.calendar.google.com") === -1) {
            var delBtn = document.createElement("button");
            delBtn.type = "button";
            delBtn.className = "popover-delete-btn";
            delBtn.title = tr("event_delete_title");
            delBtn.textContent = "×";
            delBtn.addEventListener("click", function (e) {
              e.stopPropagation();
              delBtn.disabled = true;
              DCG.api
                .deleteEvent(evt.id, evt.calendar_id, cell.year, cell.month)
                .then(function () {
                  if (dom.popoverStatus) {
                    dom.popoverStatus.textContent = tr("event_deleted");
                  }
                  if (DCG.refreshCalendar) {
                    DCG.refreshCalendar();
                  }
                  closeDayPopover();
                })
                .catch(function (err) {
                  delBtn.disabled = false;
                  if (dom.popoverStatus) {
                    dom.popoverStatus.textContent = formatApiError(err);
                  }
                });
            });
            right.appendChild(delBtn);
          }

          top.appendChild(title);
          top.appendChild(right);
          card.appendChild(top);

          var metaParts = [];
          if (evt.calendar_name) metaParts.push(evt.calendar_name);
          if (evt.location) metaParts.push(evt.location);
          if (metaParts.length > 0) {
            var meta = document.createElement("div");
            meta.className = "popover-event-meta";
            meta.textContent = metaParts.join(" · ");
            card.appendChild(meta);
          }

          dom.popoverEvents.appendChild(card);
        })(cell.events[i]);
      }
    }

    dom.popoverBackdrop.classList.remove("is-hidden");
  }

  function closeDayPopover() {
    openPopoverCell = null;
    dom.popoverBackdrop.classList.add("is-hidden");
  }

  function refreshOpenPopover() {
    if (openPopoverCell && dom.popoverBackdrop && !dom.popoverBackdrop.classList.contains("is-hidden")) {
      openDayPopover(openPopoverCell);
    }
  }

  function reflowVisibleEvents() {
    if (!currentGrid || !dom.calendarGrid) return;
    var firstContainer = dom.calendarGrid.querySelector(".day-events");
    if (!firstContainer) return;

    var capacity = computeSlotCapacity(firstContainer);
    var containers = dom.calendarGrid.querySelectorAll(".day-events");
    for (var i = 0; i < containers.length; i++) {
      var cell = currentGrid.cells[i];
      if (cell) {
        populateCellEvents(containers[i], cell.events, cell, capacity);
      }
    }
  }

  function observeGridResize() {
    if (resizeObserver) {
      resizeObserver.disconnect();
    }
    if (typeof ResizeObserver === "undefined") {
      return;
    }
    var firstContainer = dom.calendarGrid.querySelector(".day-events");
    if (!firstContainer) return;

    resizeObserver = new ResizeObserver(function () {
      reflowVisibleEvents();
    });
    resizeObserver.observe(firstContainer);
  }

  function renderGrid(gridData) {
    currentGrid = gridData;
    dom.monthTitle.textContent = gridData.monthTitle || gridData.monthTitleKo;

    // Weekday headers
    dom.weekdayRow.innerHTML = "";
    for (var h = 0; h < gridData.headers.length; h++) {
      var hdr = gridData.headers[h];
      var wCell = document.createElement("div");
      wCell.className =
        "weekday-cell" + (hdr.isSun ? " is-sun" : "") + (hdr.isSat ? " is-sat" : "");
      wCell.textContent = hdr.label;
      dom.weekdayRow.appendChild(wCell);
    }

    // Calendar cells
    dom.calendarGrid.style.setProperty("--grid-rows", String(gridData.rows));
    dom.calendarGrid.innerHTML = "";

    var totalCells = gridData.cells.length;
    for (var i = 0; i < totalCells; i++) {
      (function (cell, index) {
        var el = document.createElement("div");
        var cls = "day-cell";
        if (!cell.isCurrentMonth) cls += " is-outside";
        if (cell.isToday) cls += " is-today";
        if (cell.isSun) cls += " is-sun";
        if (cell.isSat) cls += " is-sat";
        if (index >= totalCells - 7) cls += " is-last-row";
        el.className = cls;

        var head = document.createElement("div");
        head.className = "day-cell-head";

        var num = document.createElement("span");
        num.className = "day-number";
        num.textContent = String(cell.day);
        head.appendChild(num);

        var evBox = document.createElement("div");
        evBox.className = "day-events";

        el.appendChild(head);
        el.appendChild(evBox);

        el.addEventListener("click", function (e) {
          e.stopPropagation();
          openDayPopover(cell);
        });

        dom.calendarGrid.appendChild(el);
      })(gridData.cells[i], i);
    }

    // First pass with estimated capacity, then refine once layout settles
    global.requestAnimationFrame(function () {
      reflowVisibleEvents();
      observeGridResize();
    });
  }

  DCG.renderer = {
    init: function () {
      cacheDom();
      applyVisualSettings();
      renderClock(new Date());

      dom.popoverBackdrop.addEventListener("click", function (e) {
        e.stopPropagation();
        if (e.target === dom.popoverBackdrop) {
          closeDayPopover();
        }
      });
      var closeBtn = document.getElementById("btn-close-popover");
      if (closeBtn) {
        closeBtn.addEventListener("click", function (e) {
          e.stopPropagation();
          closeDayPopover();
        });
      }
      var popoverCard = document.getElementById("day-popover");
      if (popoverCard) {
        popoverCard.addEventListener("click", function (e) {
          e.stopPropagation();
        });
      }
      if (dom.btnToggleAddEvent && dom.popoverAddForm) {
        dom.btnToggleAddEvent.addEventListener("click", function (e) {
          e.stopPropagation();
          var hidden = dom.popoverAddForm.classList.toggle("is-hidden");
          if (!hidden && dom.evtTitleInput) {
            dom.evtTitleInput.focus();
          }
        });
      }
      if (dom.btnCancelAddEvent && dom.popoverAddForm) {
        dom.btnCancelAddEvent.addEventListener("click", function (e) {
          e.stopPropagation();
          dom.popoverAddForm.classList.add("is-hidden");
        });
      }
      if (dom.evtAllDayInput && dom.evtTimeInputs) {
        dom.evtAllDayInput.addEventListener("change", function () {
          dom.evtTimeInputs.classList.toggle("is-hidden", dom.evtAllDayInput.checked);
        });
      }
      if (dom.popoverAddForm) {
        dom.popoverAddForm.addEventListener("submit", function (e) {
          e.preventDefault();
          e.stopPropagation();
          if (!openPopoverCell || !dom.evtTitleInput || !dom.evtCalendarSelect) return;
          var titleVal = dom.evtTitleInput.value.trim();
          var calId = dom.evtCalendarSelect.value;
          if (!titleVal || !calId) return;

          var isAllDay = Boolean(dom.evtAllDayInput && dom.evtAllDayInput.checked);
          var payload = {
            calendar_id: calId,
            title: titleVal,
            date: openPopoverCell.iso,
            is_all_day: isAllDay,
            start_time: isAllDay ? null : (dom.evtStartInput && dom.evtStartInput.value) || "09:00",
            end_time: isAllDay ? null : (dom.evtEndInput && dom.evtEndInput.value) || "10:00",
            location: ""
          };

          if (dom.popoverStatus) {
            dom.popoverStatus.textContent = tr("event_saving");
          }
          DCG.api
            .createEvent(payload)
            .then(function () {
              if (dom.popoverStatus) {
                dom.popoverStatus.textContent = tr("event_saved");
              }
              dom.popoverAddForm.classList.add("is-hidden");
              dom.evtTitleInput.value = "";
              if (DCG.refreshCalendar) {
                DCG.refreshCalendar();
              }
              closeDayPopover();
            })
            .catch(function (err) {
              if (dom.popoverStatus) {
                dom.popoverStatus.textContent = formatApiError(err);
              }
            });
        });
      }
    },
    applyVisualSettings: applyVisualSettings,
    renderClock: renderClock,
    renderSyncStatus: renderSyncStatus,
    setSyncingState: setSyncingState,
    renderLegend: renderLegend,
    renderGrid: renderGrid,
    reflowVisibleEvents: reflowVisibleEvents,
    refreshOpenPopover: refreshOpenPopover,
    closeDayPopover: closeDayPopover
  };
})(window);
