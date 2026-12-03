(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});
  var KEY_PREFIX = "dcg_month_cache_v1_";
  var APPEARANCE_KEY = "dcg_appearance_v1";

  function monthKey(year, month) {
    var m = month < 10 ? "0" + month : String(month);
    return KEY_PREFIX + year + "-" + m;
  }

  DCG.storage = {
    saveMonthPayload: function (year, month, payload) {
      try {
        var record = {
          savedAt: new Date().toISOString(),
          payload: payload
        };
        global.localStorage.setItem(monthKey(year, month), JSON.stringify(record));
      } catch (_err) {
        // Ignore storage quota or restricted file:// storage errors
      }
    },

    loadMonthPayload: function (year, month) {
      try {
        var raw = global.localStorage.getItem(monthKey(year, month));
        if (!raw) return null;
        var parsed = JSON.parse(raw);
        if (parsed && parsed.payload) {
          return parsed;
        }
      } catch (_err) {
        return null;
      }
      return null;
    },

    saveAppearance: function (appearance) {
      try {
        global.localStorage.setItem(APPEARANCE_KEY, JSON.stringify(appearance));
      } catch (_err) {
        // Ignore restricted storage errors
      }
    },

    loadAppearance: function () {
      try {
        var raw = global.localStorage.getItem(APPEARANCE_KEY);
        if (!raw) return null;
        var parsed = JSON.parse(raw);
        if (parsed && typeof parsed === "object") {
          return parsed;
        }
      } catch (_err) {
        return null;
      }
      return null;
    }
  };
})(window);
