(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  DCG.config = {
    host: "127.0.0.1",
    port: 18420,
    pollIntervalMs: 300000, // 5 minutes
    requestTimeoutMs: 6000,
    bottomMarginVh: 6,
    weekStart: 0, // 0 = Sunday, 1 = Monday
    showSeconds: true,
    demoMode: false,
    defaultAppearance: {
      background_mode: "default",
      background_color: "#1c2430",
      image_fit: "cover",
      bg_blur: 0,
      bg_darken: 18,
      bg_brightness: 100,
      glass_opacity: 32,
      glass_blur: 24,
      glass_sheen: 70,
      glass_tone: "dark",
      widget_backdrop: "clear",
      ui_text_scale: 100,
      event_text_scale: 100,
      auto_text_scale: false,
      language: "auto",
      has_custom_image: false,
      image_version: null
    }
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
