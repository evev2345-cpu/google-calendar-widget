(function (global) {
  "use strict";

  var DCG = (global.DCG = global.DCG || {});

  var state = {
    serverSettings: Object.assign({}, DCG.config.defaultAppearance),
    weOverrideEnabled: false,
    weOverrides: {},
    draftSettings: null,
    localFilePreviewDataUrl: null,
    weImageUrl: null
  };

  var dom = {};
  var widgetUnlocked = false;
  var autoPinOnDrawerClose = false;

  function tr(key, vars) {
    return DCG.i18n && DCG.i18n.t ? DCG.i18n.t(key, vars) : key;
  }

  function cacheDom() {
    dom.bgVisual = document.getElementById("bg-visual");
    dom.bgImageEl = document.getElementById("bg-image-el");
    dom.drawerBackdrop = document.getElementById("appearance-drawer-backdrop");
    dom.drawer = document.getElementById("appearance-drawer");
    dom.btnOpen = document.getElementById("btn-open-settings");
    dom.btnClose = document.getElementById("btn-close-drawer");
    dom.btnSave = document.getElementById("btn-ui-save");
    dom.btnReset = document.getElementById("btn-ui-reset");
    dom.status = document.getElementById("ui-drawer-status");

    dom.language = document.getElementById("ui-language");
    dom.uiTextScale = document.getElementById("ui-text-scale");
    dom.eventTextScale = document.getElementById("ui-event-text-scale");
    dom.autoTextScale = document.getElementById("ui-auto-text-scale");

    dom.mode = document.getElementById("ui-bg-mode");
    dom.fileInput = document.getElementById("ui-bg-file");
    dom.fit = document.getElementById("ui-image-fit");
    dom.color = document.getElementById("ui-bg-color");
    dom.bgBlur = document.getElementById("ui-bg-blur");
    dom.bgDarken = document.getElementById("ui-bg-darken");
    dom.bgBrightness = document.getElementById("ui-bg-brightness");
    dom.glassOpacity = document.getElementById("ui-glass-opacity");
    dom.glassBlur = document.getElementById("ui-glass-blur");
    dom.glassSheen = document.getElementById("ui-glass-sheen");
    dom.glassTone = document.getElementById("ui-glass-tone");
    dom.btnDesktopMode = document.getElementById("btn-ui-desktop-mode");
    dom.btnToggleUnlock = document.getElementById("btn-ui-toggle-unlock");
    dom.btnResetPos = document.getElementById("btn-ui-reset-pos");
    dom.btnOpenSetup = document.getElementById("btn-ui-open-setup");

    dom.imageSection = document.getElementById("ui-image-section");
    dom.fitSection = document.getElementById("ui-fit-section");
    dom.solidSection = document.getElementById("ui-solid-section");

    dom.lblUiTextScale = document.getElementById("ui-lbl-ui-text-scale");
    dom.lblEventTextScale = document.getElementById("ui-lbl-event-text-scale");
    dom.lblColor = document.getElementById("ui-lbl-color");
    dom.lblBgBlur = document.getElementById("ui-lbl-bg-blur");
    dom.lblBgDarken = document.getElementById("ui-lbl-bg-darken");
    dom.lblBgBrightness = document.getElementById("ui-lbl-bg-brightness");
    dom.lblGlassOpacity = document.getElementById("ui-lbl-glass-opacity");
    dom.lblGlassBlur = document.getElementById("ui-lbl-glass-blur");
    dom.lblGlassSheen = document.getElementById("ui-lbl-glass-sheen");
  }

  function weColorToHex(rgbString) {
    var parts = String(rgbString || "").trim().split(/\s+/);
    if (parts.length !== 3) return null;
    var hex = "#";
    for (var i = 0; i < 3; i++) {
      var val = parseFloat(parts[i]);
      if (!Number.isFinite(val)) return null;
      var byte = Math.max(0, Math.min(255, Math.round(val <= 1 ? val * 255 : val)));
      var str = byte.toString(16);
      hex += str.length === 1 ? "0" + str : str;
    }
    return hex;
  }

  function weFilePathToUrl(rawPath) {
    var trimmed = String(rawPath || "").trim();
    if (!trimmed) return null;
    if (/^(https?:|file:|data:|blob:)/i.test(trimmed)) {
      return trimmed;
    }
    var normalized = trimmed.replace(/\\/g, "/");
    if (!normalized.startsWith("/")) {
      normalized = "/" + normalized;
    }
    return "file://" + encodeURI(normalized);
  }

  function getEffectiveSettings() {
    if (state.draftSettings) {
      return state.draftSettings;
    }
    if (state.weOverrideEnabled) {
      return Object.assign({}, state.serverSettings, state.weOverrides);
    }
    return state.serverSettings;
  }

  function applyEffectiveAppearance() {
    var cfg = getEffectiveSettings();
    var root = document.documentElement;

    var bgBlur = Math.max(0, Math.min(30, Number(cfg.bg_blur) || 0));
    var bgDarken = Math.max(0, Math.min(70, Number(cfg.bg_darken) || 0));
    var bgBrightness = Math.max(50, Math.min(150, Number(cfg.bg_brightness) || 100));
    var rawOpacity = Number(cfg.glass_opacity);
    var glassOpacity = Number.isFinite(rawOpacity) ? Math.max(0, Math.min(80, rawOpacity)) : 32;
    var glassBlur = Math.max(0, Math.min(40, Number(cfg.glass_blur) || 0));
    var rawSheen = Number(cfg.glass_sheen);
    var glassSheen = Number.isFinite(rawSheen) ? Math.max(0, Math.min(100, rawSheen)) : 70;
    var glassTone = cfg.glass_tone === "light" ? "light" : "dark";
    var solidColor = cfg.background_color || "#1c2430";
    var imageFit = cfg.image_fit === "contain" ? "contain" : "cover";

    var rawUiScale = Number(cfg.ui_text_scale);
    var uiTextScale = Number.isFinite(rawUiScale) ? Math.max(75, Math.min(150, rawUiScale)) : 100;
    var rawEventScale = Number(cfg.event_text_scale);
    var eventTextScale = Number.isFinite(rawEventScale) ? Math.max(75, Math.min(150, rawEventScale)) : 100;
    var autoTextScale = Boolean(cfg.auto_text_scale);
    var language = cfg.language === "ko" || cfg.language === "en" ? cfg.language : "auto";

    // Edge-bleed scale compensation prevents transparent edges when blurring Layer 1
    var blurScale = (1 + bgBlur * 0.0045).toFixed(4);

    root.setAttribute("data-glass-tone", glassTone);
    root.setAttribute("data-auto-text-scale", autoTextScale ? "true" : "false");
    root.style.setProperty("--bg-solid-color", solidColor);
    root.style.setProperty("--bg-blur", bgBlur + "px");
    root.style.setProperty("--bg-blur-scale", blurScale);
    root.style.setProperty("--bg-brightness", bgBrightness + "%");
    root.style.setProperty("--bg-darken", (bgDarken / 100).toFixed(3));
    root.style.setProperty("--glass-opacity", (glassOpacity / 100).toFixed(3));
    root.style.setProperty("--glass-blur", glassBlur + "px");
    root.style.setProperty("--glass-sheen", (glassSheen / 100).toFixed(3));
    root.style.setProperty("--ui-text-scale", (uiTextScale / 100).toFixed(3));
    root.style.setProperty("--event-text-scale", (eventTextScale / 100).toFixed(3));

    if (DCG.i18n && DCG.i18n.setLanguage) {
      DCG.i18n.setLanguage(language);
    }

    if (DCG.renderer && DCG.renderer.reflowVisibleEvents) {
      global.requestAnimationFrame(function () {
        DCG.renderer.reflowVisibleEvents();
      });
    }

    if (
      root.classList.contains("is-widget-mode") &&
      global.pywebview &&
      global.pywebview.api &&
      global.pywebview.api.set_backdrop
    ) {
      global.pywebview.api.set_backdrop("clear", glassTone !== "light");
    }

    if (!dom.bgVisual || !dom.bgImageEl) return;

    var mode = cfg.background_mode || "default";
    var imageSrc = null;

    if (mode === "image") {
      if (state.weOverrideEnabled && state.weImageUrl) {
        imageSrc = state.weImageUrl;
      } else if (state.localFilePreviewDataUrl) {
        imageSrc = state.localFilePreviewDataUrl;
      } else if (cfg.has_custom_image) {
        var ver = cfg.image_version ? "?v=" + encodeURIComponent(cfg.image_version) : "";
        imageSrc = DCG.getApiBase() + "/api/appearance/background-image" + ver;
      }
      if (!imageSrc) {
        mode = "default";
      }
    }

    dom.bgVisual.classList.remove("is-default", "is-image", "is-solid", "fit-cover", "fit-contain");
    if (mode === "image" && imageSrc) {
      dom.bgVisual.classList.add("is-image", "fit-" + imageFit);
      if (dom.bgImageEl.getAttribute("src") !== imageSrc) {
        dom.bgImageEl.setAttribute("src", imageSrc);
      }
    } else if (mode === "solid") {
      dom.bgVisual.classList.add("is-solid");
    } else {
      dom.bgVisual.classList.add("is-default");
    }
  }

  function syncFormFromSettings(cfg) {
    if (!dom.mode) return;
    if (dom.language) {
      dom.language.value = cfg.language === "ko" || cfg.language === "en" ? cfg.language : "auto";
    }
    if (dom.uiTextScale) {
      dom.uiTextScale.value = String(cfg.ui_text_scale !== undefined ? cfg.ui_text_scale : 100);
    }
    if (dom.eventTextScale) {
      dom.eventTextScale.value = String(cfg.event_text_scale !== undefined ? cfg.event_text_scale : 100);
    }
    if (dom.autoTextScale) {
      dom.autoTextScale.checked = Boolean(cfg.auto_text_scale);
    }
    dom.mode.value = cfg.background_mode || "default";
    dom.fit.value = cfg.image_fit || "cover";
    dom.color.value = cfg.background_color || "#1c2430";
    dom.bgBlur.value = String(cfg.bg_blur !== undefined ? cfg.bg_blur : 0);
    dom.bgDarken.value = String(cfg.bg_darken !== undefined ? cfg.bg_darken : 18);
    dom.bgBrightness.value = String(cfg.bg_brightness !== undefined ? cfg.bg_brightness : 100);
    dom.glassOpacity.value = String(cfg.glass_opacity !== undefined ? cfg.glass_opacity : 32);
    dom.glassBlur.value = String(cfg.glass_blur !== undefined ? cfg.glass_blur : 24);
    if (dom.glassSheen) {
      dom.glassSheen.value = String(cfg.glass_sheen !== undefined ? cfg.glass_sheen : 70);
    }
    dom.glassTone.value = cfg.glass_tone === "light" ? "light" : "dark";
    updateUnlockButtonLabel();
    updateDrawerVisibilityAndLabels();
  }

  function updateUnlockButtonLabel() {
    if (!dom.btnToggleUnlock) return;
    dom.btnToggleUnlock.textContent = widgetUnlocked ? tr("btn_unlock_off") : tr("btn_unlock_on");
  }

  function updateDrawerVisibilityAndLabels() {
    if (!dom.mode) return;
    var mode = dom.mode.value;
    dom.imageSection.style.display = mode === "image" ? "flex" : "none";
    dom.fitSection.style.display = mode === "image" ? "flex" : "none";
    dom.solidSection.style.display = mode === "solid" ? "flex" : "none";

    if (dom.lblUiTextScale && dom.uiTextScale) {
      dom.lblUiTextScale.textContent = dom.uiTextScale.value + "%";
    }
    if (dom.lblEventTextScale && dom.eventTextScale) {
      dom.lblEventTextScale.textContent = dom.eventTextScale.value + "%";
    }
    dom.lblColor.textContent = dom.color.value;
    dom.lblBgBlur.textContent = dom.bgBlur.value + "px";
    dom.lblBgDarken.textContent = dom.bgDarken.value + "%";
    dom.lblBgBrightness.textContent = dom.bgBrightness.value + "%";
    dom.lblGlassOpacity.textContent = dom.glassOpacity.value + "%";
    dom.lblGlassBlur.textContent = dom.glassBlur.value + "px";
    if (dom.lblGlassSheen && dom.glassSheen) {
      dom.lblGlassSheen.textContent = dom.glassSheen.value + "%";
    }

    var swatches = dom.drawer.querySelectorAll(".drawer-swatch");
    for (var i = 0; i < swatches.length; i++) {
      var sw = swatches[i];
      sw.classList.toggle(
        "active",
        sw.getAttribute("data-color").toLowerCase() === dom.color.value.toLowerCase()
      );
    }
  }

  function readDraftFromForm() {
    return {
      background_mode: dom.mode.value,
      background_color: dom.color.value,
      image_fit: dom.fit.value,
      bg_blur: Number(dom.bgBlur.value),
      bg_darken: Number(dom.bgDarken.value),
      bg_brightness: Number(dom.bgBrightness.value),
      glass_opacity: Number(dom.glassOpacity.value),
      glass_blur: Number(dom.glassBlur.value),
      glass_sheen: dom.glassSheen ? Number(dom.glassSheen.value) : 70,
      glass_tone: dom.glassTone.value,
      widget_backdrop: "clear",
      ui_text_scale: dom.uiTextScale ? Number(dom.uiTextScale.value) : 100,
      event_text_scale: dom.eventTextScale ? Number(dom.eventTextScale.value) : 100,
      auto_text_scale: dom.autoTextScale ? Boolean(dom.autoTextScale.checked) : false,
      language: dom.language ? dom.language.value : "auto",
      has_custom_image: Boolean(state.serverSettings.has_custom_image || state.localFilePreviewDataUrl),
      image_version: state.serverSettings.image_version || null
    };
  }

  function onDraftChanged() {
    updateDrawerVisibilityAndLabels();
    state.draftSettings = readDraftFromForm();
    applyEffectiveAppearance();
    updateUnlockButtonLabel();
  }

  function openDrawer(fromHotspot) {
    if (!dom.drawerBackdrop) return;
    autoPinOnDrawerClose = Boolean(fromHotspot);
    state.draftSettings = Object.assign({}, getEffectiveSettings());
    syncFormFromSettings(state.draftSettings);
    dom.status.textContent = state.weOverrideEnabled ? tr("status_we_override") : "";
    dom.drawerBackdrop.classList.remove("is-hidden");
  }

  function closeDrawer(discardDraft) {
    if (!dom.drawerBackdrop) return;
    dom.drawerBackdrop.classList.add("is-hidden");
    if (discardDraft) {
      state.draftSettings = null;
      state.localFilePreviewDataUrl = null;
      applyEffectiveAppearance();
    }
    if (autoPinOnDrawerClose && !widgetUnlocked) {
      autoPinOnDrawerClose = false;
      if (global.pywebview && global.pywebview.api && global.pywebview.api.set_mode) {
        global.pywebview.api.set_mode("desktop");
      }
    } else {
      autoPinOnDrawerClose = false;
    }
  }

  function bindEvents() {
    if (dom.btnOpen) {
      dom.btnOpen.addEventListener("click", function (e) {
        e.stopPropagation();
        openDrawer();
      });
    }
    if (dom.btnClose) {
      dom.btnClose.addEventListener("click", function (e) {
        e.stopPropagation();
        closeDrawer(true);
      });
    }
    if (dom.drawerBackdrop) {
      dom.drawerBackdrop.addEventListener("click", function (e) {
        e.stopPropagation();
        if (e.target === dom.drawerBackdrop) {
          closeDrawer(true);
        }
      });
    }
    if (dom.drawer) {
      dom.drawer.addEventListener("click", function (e) {
        e.stopPropagation();
      });
    }

    var inputs = [
      dom.language, dom.uiTextScale, dom.eventTextScale, dom.autoTextScale,
      dom.mode, dom.fit, dom.color, dom.bgBlur,
      dom.bgDarken, dom.bgBrightness, dom.glassOpacity, dom.glassBlur, dom.glassSheen, dom.glassTone
    ];
    for (var i = 0; i < inputs.length; i++) {
      if (inputs[i]) {
        inputs[i].addEventListener("input", onDraftChanged);
        inputs[i].addEventListener("change", onDraftChanged);
      }
    }

    if (dom.btnDesktopMode) {
      dom.btnDesktopMode.addEventListener("click", function (e) {
        e.stopPropagation();
        closeDrawer(false);
        if (global.pywebview && global.pywebview.api && global.pywebview.api.set_mode) {
          global.pywebview.api.set_mode("desktop");
        }
      });
    }
    if (dom.btnToggleUnlock) {
      dom.btnToggleUnlock.addEventListener("click", function (e) {
        e.stopPropagation();
        if (global.pywebview && global.pywebview.api && global.pywebview.api.toggle_unlock) {
          global.pywebview.api.toggle_unlock().then(function (unlocked) {
            widgetUnlocked = Boolean(unlocked);
            updateUnlockButtonLabel();
          });
        }
      });
    }
    if (dom.btnResetPos) {
      dom.btnResetPos.addEventListener("click", function (e) {
        e.stopPropagation();
        if (global.pywebview && global.pywebview.api && global.pywebview.api.reset_position) {
          global.pywebview.api.reset_position();
        }
      });
    }
    if (dom.btnOpenSetup) {
      dom.btnOpenSetup.addEventListener("click", function (e) {
        e.stopPropagation();
        if (global.pywebview && global.pywebview.api && global.pywebview.api.open_setup) {
          global.pywebview.api.open_setup();
        }
      });
    }

    var swatches = dom.drawer ? dom.drawer.querySelectorAll(".drawer-swatch") : [];
    for (var s = 0; s < swatches.length; s++) {
      swatches[s].addEventListener("click", function (e) {
        e.stopPropagation();
        dom.color.value = this.getAttribute("data-color");
        dom.mode.value = "solid";
        onDraftChanged();
      });
    }

    if (dom.fileInput) {
      dom.fileInput.addEventListener("change", function () {
        var file = dom.fileInput.files && dom.fileInput.files[0];
        if (!file) return;
        dom.mode.value = "image";
        dom.status.textContent = tr("status_uploading");

        var reader = new FileReader();
        reader.onload = function (ev) {
          state.localFilePreviewDataUrl = ev.target && ev.target.result;
          onDraftChanged();
        };
        reader.readAsDataURL(file);

        DCG.api
          .uploadBackgroundImage(file)
          .then(function (saved) {
            state.serverSettings = saved;
            state.localFilePreviewDataUrl = null;
            DCG.storage.saveAppearance(saved);
            state.draftSettings = Object.assign({}, saved);
            syncFormFromSettings(saved);
            applyEffectiveAppearance();
            dom.status.textContent = tr("status_uploaded");
          })
          .catch(function (err) {
            dom.status.textContent = tr("status_upload_failed", { err: err.message || "offline" });
          });
      });
    }

    if (dom.btnSave) {
      dom.btnSave.addEventListener("click", function (e) {
        e.stopPropagation();
        var payload = readDraftFromForm();
        dom.status.textContent = tr("status_saving");
        DCG.api
          .saveAppearance({
            background_mode: payload.background_mode,
            background_color: payload.background_color,
            image_fit: payload.image_fit,
            bg_blur: payload.bg_blur,
            bg_darken: payload.bg_darken,
            bg_brightness: payload.bg_brightness,
            glass_opacity: payload.glass_opacity,
            glass_blur: payload.glass_blur,
            glass_sheen: payload.glass_sheen,
            glass_tone: payload.glass_tone,
            widget_backdrop: "clear",
            ui_text_scale: payload.ui_text_scale,
            event_text_scale: payload.event_text_scale,
            auto_text_scale: payload.auto_text_scale,
            language: payload.language
          })
          .then(function (saved) {
            state.serverSettings = saved;
            state.draftSettings = null;
            state.localFilePreviewDataUrl = null;
            DCG.storage.saveAppearance(saved);
            applyEffectiveAppearance();
            dom.status.textContent = tr("status_saved");
            closeDrawer(false);
          })
          .catch(function () {
            state.serverSettings = Object.assign({}, state.serverSettings, payload);
            state.draftSettings = null;
            DCG.storage.saveAppearance(state.serverSettings);
            applyEffectiveAppearance();
            dom.status.textContent = tr("status_offline_saved");
          });
      });
    }

    if (dom.btnReset) {
      dom.btnReset.addEventListener("click", function (e) {
        e.stopPropagation();
        DCG.api
          .resetAppearance()
          .then(function (defaults) {
            state.serverSettings = defaults;
            state.draftSettings = Object.assign({}, defaults);
            state.localFilePreviewDataUrl = null;
            DCG.storage.saveAppearance(defaults);
            syncFormFromSettings(defaults);
            applyEffectiveAppearance();
            dom.status.textContent = tr("status_reset");
          })
          .catch(function () {
            var defaults = Object.assign({}, DCG.config.defaultAppearance);
            state.serverSettings = defaults;
            state.draftSettings = Object.assign({}, defaults);
            state.localFilePreviewDataUrl = null;
            DCG.storage.saveAppearance(defaults);
            syncFormFromSettings(defaults);
            applyEffectiveAppearance();
            dom.status.textContent = tr("status_reset");
          });
      });
    }
  }

  DCG.appearance = {
    init: function () {
      cacheDom();
      var cached = DCG.storage.loadAppearance();
      if (cached) {
        state.serverSettings = Object.assign({}, DCG.config.defaultAppearance, cached);
      }
      applyEffectiveAppearance();
      bindEvents();
    },

    syncFromBackend: function () {
      return DCG.api
        .fetchAppearance()
        .then(function (remote) {
          state.serverSettings = Object.assign({}, DCG.config.defaultAppearance, remote);
          DCG.storage.saveAppearance(state.serverSettings);
          if (!state.draftSettings) {
            applyEffectiveAppearance();
          }
          return state.serverSettings;
        })
        .catch(function () {
          return state.serverSettings;
        });
    },

    applyWallpaperProperties: function (properties) {
      if (!properties) return;
      if (properties.use_we_appearance !== undefined) {
        state.weOverrideEnabled = Boolean(properties.use_we_appearance.value);
      }
      if (properties.we_bg_mode !== undefined) {
        state.weOverrides.background_mode = String(properties.we_bg_mode.value || "default");
      }
      if (properties.we_bg_image !== undefined) {
        state.weImageUrl = weFilePathToUrl(properties.we_bg_image.value);
      }
      if (properties.we_image_fit !== undefined) {
        state.weOverrides.image_fit = String(properties.we_image_fit.value || "cover");
      }
      if (properties.we_bg_color !== undefined) {
        var hex = weColorToHex(properties.we_bg_color.value);
        if (hex) state.weOverrides.background_color = hex;
      }
      if (properties.we_bg_blur !== undefined) {
        state.weOverrides.bg_blur = Number(properties.we_bg_blur.value);
      }
      if (properties.we_bg_darken !== undefined) {
        state.weOverrides.bg_darken = Number(properties.we_bg_darken.value);
      }
      if (properties.we_bg_brightness !== undefined) {
        state.weOverrides.bg_brightness = Number(properties.we_bg_brightness.value);
      }
      if (properties.we_glass_opacity !== undefined) {
        state.weOverrides.glass_opacity = Number(properties.we_glass_opacity.value);
      }
      if (properties.we_glass_blur !== undefined) {
        state.weOverrides.glass_blur = Number(properties.we_glass_blur.value);
      }
      if (properties.we_glass_tone !== undefined) {
        state.weOverrides.glass_tone = String(properties.we_glass_tone.value || "dark");
      }
      applyEffectiveAppearance();
    },

    getLanguageMode: function () {
      var cfg = getEffectiveSettings();
      return cfg.language === "ko" || cfg.language === "en" ? cfg.language : "auto";
    },

    setWidgetUnlockedState: function (unlocked) {
      widgetUnlocked = Boolean(unlocked);
      updateUnlockButtonLabel();
    },

    openDrawer: openDrawer,
    closeDrawer: closeDrawer
  };
})(window);
