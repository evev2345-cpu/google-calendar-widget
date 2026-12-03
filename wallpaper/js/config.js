(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  DCG.config = {
    host: "127.0.0.1",
    port: 18420,
    pollIntervalMs: 300000, // 5 minutes
    requestTimeoutMs: 6000,
    blurStrength: 18,
    bottomMarginVh: 6,
    weekStart: 0, // 0 = Sunday, 1 = Monday
    showSeconds: true,
    demoMode: false
  };

  DCG.getApiBase = function () {
    return "http://" + DCG.config.host + ":" + DCG.config.port;
  };

  DCG.sanitizePort = function (value) {
    var parsed = parseInt(String(value || "").trim(), 10);
    if (Number.isFinite(parsed) && parsed >= 1 && parsed <= 65535) {
      return parsed;
    }
    return 18420;
  };
})(window);
