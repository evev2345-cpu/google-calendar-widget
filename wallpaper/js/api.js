(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  function fetchWithTimeout(url, options, timeoutMs) {
    var controller = typeof AbortController !== "undefined" ? new AbortController() : null;
    var timerId = null;

    var fetchOpts = Object.assign({}, options || {});
    if (controller) {
      fetchOpts.signal = controller.signal;
      timerId = global.setTimeout(function () {
        controller.abort();
      }, timeoutMs || DCG.config.requestTimeoutMs);
    }

    return global.fetch(url, fetchOpts).finally(function () {
      if (timerId !== null) {
        global.clearTimeout(timerId);
      }
    });
  }

  DCG.api = {
    fetchMonth: function (year, month) {
      if (DCG.config.demoMode) {
        return Promise.resolve({
          source: "demo",
          payload: DCG.mockData.getMonthPayload(year, month)
        });
      }

      var url =
        DCG.getApiBase() +
        "/api/calendar/month?year=" +
        encodeURIComponent(year) +
        "&month=" +
        encodeURIComponent(month);

      return fetchWithTimeout(url, { method: "GET" }, DCG.config.requestTimeoutMs)
        .then(function (res) {
          if (!res.ok) {
            throw new Error("HTTP " + res.status);
          }
          return res.json();
        })
        .then(function (payload) {
          var syncState = (payload && payload.sync_status && payload.sync_status.status) || "connected";
          // Only overwrite browser cache when backend returned authenticated or cached real data
          if (payload && payload.sync_status && (payload.sync_status.authenticated || (payload.events && payload.events.length > 0))) {
            DCG.storage.saveMonthPayload(year, month, payload);
          }
          return {
            source: syncState,
            payload: payload
          };
        })
        .catch(function () {
          var cached = DCG.storage.loadMonthPayload(year, month);
          if (cached && cached.payload) {
            var cachedPayload = Object.assign({}, cached.payload);
            cachedPayload.sync_status = Object.assign({}, cachedPayload.sync_status || {}, {
              status: "offline",
              from_cache: true,
              message: "백엔드 오프라인 · 브라우저 캐시 표시 중"
            });
            return {
              source: "local_cache",
              payload: cachedPayload
            };
          }

          return {
            source: "demo",
            payload: DCG.mockData.getMonthPayload(year, month)
          };
        });
    },

    triggerSync: function (year, month) {
      if (DCG.config.demoMode) {
        return Promise.resolve({
          ok: true,
          source: "demo",
          payload: DCG.mockData.getMonthPayload(year, month)
        });
      }

      var url =
        DCG.getApiBase() +
        "/api/sync?year=" +
        encodeURIComponent(year) +
        "&month=" +
        encodeURIComponent(month);

      return fetchWithTimeout(url, { method: "POST" }, 15000)
        .then(function (res) {
          if (!res.ok) {
            throw new Error("HTTP " + res.status);
          }
          return res.json();
        })
        .then(function () {
          return DCG.api.fetchMonth(year, month);
        });
    }
  };
})(window);
