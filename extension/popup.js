(() => {
  "use strict";

  const BROWSER_KEPT_CAP = 50;
  const UPDATE_NOTICE_TEXT = "Update Gannet to see live speed";
  const INVALID_HOST_HINT = "Site controls work on http and https pages.";
  const LEGACY_SITE_HINT = "Update Gannet to use site rules.";
  const OFFLINE_SITE_HINT = "Start Gannet to change app rules. Browser until restart works offline.";

  const KEPT_REASON_LABELS = {
    "site-rule": "Site rule",
    paused: "Capture paused",
    "force-browser": "Alt / passed to browser",
    offline: "Gannet was offline"
  };

  const SITE_MODES = [
    { id: "site-mode-use", decision: "use-gannet" },
    { id: "site-mode-restart", decision: "browser-until-restart" },
    { id: "site-mode-always", decision: "always-browser" }
  ];

  const SITE_FEEDBACK = {
    "use-gannet": "Gannet will handle downloads on this site.",
    "browser-until-restart": "Browser keeps downloads from this site until restart.",
    "always-browser": "Always use browser for this site."
  };

  function getEl(id) {
    if (typeof document === "undefined" || !document || typeof document.getElementById !== "function") {
      return null;
    }
    return document.getElementById(id) || null;
  }

  const statusDot = getEl("status-dot");
  const statusText = getEl("status-text");
  const statusSpeed = getEl("status-speed");
  const updateNotice = getEl("update-notice");
  const versionBadge = getEl("version-badge");
  const openAppBtn = getEl("open-app-btn");
  const settingsBtn = getEl("settings-btn");
  const settingsPanel = getEl("settings-panel");
  const pauseToggle = getEl("pause-toggle");
  const captureSubtext = getEl("capture-subtext");
  const cookiesBtn = getEl("cookies-btn");
  const refreshRulesBtn = getEl("refresh-rules-btn");
  const feedbackBar = getEl("feedback-bar");
  const siteHostEl = getEl("site-host");
  const siteHintEl = getEl("site-hint");
  const keptEmptyEl = getEl("kept-empty");
  const keptListEl = getEl("kept-list");
  const siteRadioEls = SITE_MODES.map((entry) => ({
    decision: entry.decision,
    el: getEl(entry.id)
  }));

  let activeTab = null;
  let isPaused = false;
  let isConnected = false;
  let isLegacyApp = false;
  let siteRuleUnsupported = false;
  let hasStatusKnown = false;
  let hasPortStatus = false;
  let lastConnected = null;
  let initialized = false;
  let statusPort = null;

  let currentSiteHost = "";
  let currentSiteMode = "use-gannet";
  let siteRequestInFlight = false;

  function friendlyError(err) {
    const raw = err && err.message ? String(err.message) : String(err || "");
    if (/message port closed|native messaging host not found|specified native messaging host/i.test(raw)) {
      return "Gannet is not running — click Start Gannet.";
    }
    if (/could not establish connection|receiving end does not exist/i.test(raw)) {
      return "Gannet extension is busy — try again.";
    }
    if (/extension context invalidated/i.test(raw)) {
      return "Extension reloaded — try again.";
    }
    return raw ? raw.slice(0, 160) : "Gannet is not running — click Start Gannet.";
  }

  function showFeedback(text, tone = "ok") {
    if (!feedbackBar) return;
    if (!text) {
      feedbackBar.hidden = true;
      feedbackBar.textContent = "";
      return;
    }
    feedbackBar.textContent = tone === "error" ? friendlyError(text) : String(text);
    feedbackBar.className = "feedback" + (tone === "error" ? " is-error" : (tone === "warn" ? " is-warn" : ""));
    feedbackBar.hidden = false;
  }

  function sendRuntime(message) {
    return new Promise((resolve) => {
      try {
        if (typeof chrome === "undefined" || !chrome.runtime || typeof chrome.runtime.sendMessage !== "function") {
          resolve({ ok: false, error: "Gannet extension is unavailable." });
          return;
        }
        chrome.runtime.sendMessage(message, (reply) => {
          if (chrome.runtime && chrome.runtime.lastError) {
            resolve({ ok: false, error: friendlyError(chrome.runtime.lastError) });
            return;
          }
          resolve(reply || { ok: false, error: "No response" });
        });
      } catch (err) {
        resolve({ ok: false, error: friendlyError(err) });
      }
    });
  }

  function formatSpeed(bytesPerSec) {
    if (typeof bytesPerSec !== "number" || !Number.isFinite(bytesPerSec) || bytesPerSec < 0) {
      return "";
    }
    if (bytesPerSec === 0) return "0 B/s";
    if (bytesPerSec < 1024) return Math.round(bytesPerSec) + " B/s";
    const kb = bytesPerSec / 1024;
    if (kb < 1024) return kb.toFixed(1) + " KB/s";
    const mb = kb / 1024;
    if (mb < 1024) return mb.toFixed(1) + " MB/s";
    const gb = mb / 1024;
    return gb.toFixed(1) + " GB/s";
  }

  function normalizeRuleText(raw) {
    const value = String(raw || "").trim().toLowerCase();
    return value.length <= 512 ? value : "";
  }

  function normalizeSiteHostname(raw) {
    if (typeof raw !== "string") return "";
    const trimmed = raw.trim();
    if (!trimmed) return "";
    for (let i = 0; i < trimmed.length; i++) {
      const code = trimmed.charCodeAt(i);
      if (code > 0x7f) return "";
      const ch = trimmed[i];
      if (/\s/.test(ch) || ch === ":" || ch === "/" || ch === "\\" || ch === "?" || ch === "#" || ch === "@" || ch === "%") {
        return "";
      }
    }
    let normalized = trimmed.toLowerCase();
    if (normalized.endsWith(".")) normalized = normalized.slice(0, -1);
    if (normalized.length === 0 || normalized.length > 253) return "";
    const labels = normalized.split(".");
    for (let i = 0; i < labels.length; i++) {
      const label = labels[i];
      if (label.length === 0 || label.length > 63) return "";
      if (label[0] === "-" || label[label.length - 1] === "-") return "";
      for (let j = 0; j < label.length; j++) {
        const c = label.charCodeAt(j);
        const isLower = c >= 97 && c <= 122;
        const isDigit = c >= 48 && c <= 57;
        if (!isLower && !isDigit && c !== 45) return "";
      }
    }
    return normalized;
  }

  function wildcardMatch(pattern, value) {
    let p = 0;
    let v = 0;
    let star = -1;
    let mark = 0;
    while (v < value.length) {
      if (p < pattern.length && (pattern[p] === "?" || pattern[p] === value[v])) {
        p++;
        v++;
      } else if (p < pattern.length && pattern[p] === "*") {
        star = p++;
        mark = v;
      } else if (star >= 0) {
        p = star + 1;
        v = ++mark;
      } else {
        return false;
      }
    }
    while (p < pattern.length && pattern[p] === "*") p++;
    return p === pattern.length;
  }

  function normalizedSitePattern(raw) {
    let value = normalizeRuleText(raw);
    if (!value) return "";
    const scheme = value.indexOf("://");
    if (scheme >= 0) value = value.slice(scheme + 3);
    value = value.split(/[\/\\]/)[0];
    const at = value.lastIndexOf("@");
    if (at >= 0) value = value.slice(at + 1);
    const colon = value.indexOf(":");
    if (colon >= 0) value = value.slice(0, colon);
    return value.replace(/^\.+|\.+$/g, "");
  }

  function siteMatches(pattern, host) {
    const p = normalizedSitePattern(pattern);
    const target = String(host || "").trim().replace(/\.+$/, "").toLowerCase();
    if (!p || !target) return false;
    if (p === "*") return true;
    if (!p.includes("*") && !p.includes("?")) {
      return target === p || target.endsWith("." + p);
    }
    if (p.startsWith("*.")) {
      const root = p.slice(2);
      if (target === root || target.endsWith("." + root)) return true;
    }
    return wildcardMatch(p, target);
  }

  function extractTabHost(rawUrl) {
    if (typeof rawUrl !== "string" || !rawUrl.trim()) return "";
    let parsed;
    try {
      parsed = new URL(rawUrl);
    } catch (_) {
      return "";
    }
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return "";
    return normalizeSiteHostname(parsed.hostname);
  }

  function deriveSiteMode(host, state) {
    if (!host) return "use-gannet";
    const sessionSites = state && Array.isArray(state.sessionBrowserSites) ? state.sessionBrowserSites : [];
    if (sessionSites.some((pattern) => siteMatches(pattern, host))) {
      return "browser-until-restart";
    }
    const excludedSites = state && Array.isArray(state.excludedSites) ? state.excludedSites : [];
    if (excludedSites.some((pattern) => siteMatches(pattern, host))) {
      return "always-browser";
    }
    return "use-gannet";
  }

  function renderUpdateNotice(visible) {
    if (!updateNotice) return;
    if (visible) {
      updateNotice.textContent = UPDATE_NOTICE_TEXT;
      updateNotice.hidden = false;
    } else {
      updateNotice.hidden = true;
    }
  }

  function renderSiteHint() {
    if (!siteHintEl) return;
    let hint = "";
    if (!currentSiteHost) {
      hint = INVALID_HOST_HINT;
    } else if (isConnected && (isLegacyApp || siteRuleUnsupported)) {
      hint = LEGACY_SITE_HINT;
    } else if (hasStatusKnown && !isConnected) {
      hint = OFFLINE_SITE_HINT;
    }
    siteHintEl.textContent = hint;
    siteHintEl.hidden = !hint;
  }

  function renderSiteControls() {
    if (siteHostEl) {
      const label = currentSiteHost || "This page";
      siteHostEl.textContent = label;
      siteHostEl.title = label;
    }
    const enabled = !!currentSiteHost && !siteRequestInFlight;
    for (let i = 0; i < siteRadioEls.length; i++) {
      const entry = siteRadioEls[i];
      if (!entry.el) continue;
      const isSelected = !!currentSiteHost && entry.decision === currentSiteMode;
      entry.el.disabled = !enabled;
      entry.el.setAttribute("aria-checked", String(isSelected));
      entry.el.setAttribute("tabindex", isSelected ? "0" : "-1");
    }
    renderSiteHint();
  }

  function applyConnectionBasics(connected) {
    isConnected = !!connected;
    hasStatusKnown = true;
    if (statusDot) {
      statusDot.className = "status-dot " + (isConnected ? "status-online" : "status-offline");
    }
    if (statusText) {
      statusText.textContent = isConnected ? "Gannet is running" : "Gannet is not running";
    }
    if (openAppBtn) {
      openAppBtn.textContent = isConnected ? "Open App" : "Start Gannet";
      openAppBtn.title = isConnected ? "Bring Gannet to front" : "Start Gannet desktop app";
    }
    if (!isConnected) {
      isLegacyApp = false;
      siteRuleUnsupported = false;
      if (statusSpeed) {
        statusSpeed.textContent = "";
        statusSpeed.hidden = true;
      }
      renderUpdateNotice(false);
    }
    renderSiteHint();
  }

  function renderStatus(status) {
    const s = status && typeof status === "object" && !Array.isArray(status) ? status : null;
    const connected = !!(s && s.connected === true);
    const caps = s && s.capabilities && typeof s.capabilities === "object" && !Array.isArray(s.capabilities)
      ? s.capabilities
      : null;
    const speed = s && typeof s.totalSpeedBytesPerSec === "number" && Number.isFinite(s.totalSpeedBytesPerSec) && s.totalSpeedBytesPerSec >= 0
      ? s.totalSpeedBytesPerSec
      : null;
    const legacy = connected && ((s && s.legacyApp === true) || caps === null);

    hasPortStatus = true;
    const previousConnected = lastConnected;
    lastConnected = connected;

    applyConnectionBasics(connected);
    isLegacyApp = legacy;
    if (connected && !legacy) {
      siteRuleUnsupported = false;
    }

    if (statusSpeed) {
      if (connected && caps !== null && caps.liveSpeed === true && speed !== null) {
        statusSpeed.textContent = formatSpeed(speed);
        statusSpeed.hidden = false;
      } else {
        statusSpeed.textContent = "";
        statusSpeed.hidden = true;
      }
    }

    renderUpdateNotice(connected && (legacy || siteRuleUnsupported));
    renderSiteHint();

    if (initialized && previousConnected !== null && previousConnected !== connected) {
      void refreshPopupState();
      if (previousConnected === false && connected === true) {
        void refreshBrowserKept();
      }
    }
  }

  function renderPaused(paused) {
    isPaused = !!paused;
    if (pauseToggle) {
      pauseToggle.setAttribute("aria-checked", String(!isPaused));
    }
    if (captureSubtext) {
      if (isPaused) {
        captureSubtext.textContent = "Paused — Alt/Ctrl+click still forces links";
        captureSubtext.classList.add("is-paused");
      } else {
        captureSubtext.textContent = "Intercepting links & browser downloads";
        captureSubtext.classList.remove("is-paused");
      }
    }
  }

  function keptReasonLabel(reason) {
    if (typeof reason === "string" && Object.prototype.hasOwnProperty.call(KEPT_REASON_LABELS, reason)) {
      return KEPT_REASON_LABELS[reason];
    }
    return "Browser";
  }

  function renderBrowserKept(items) {
    if (!keptEmptyEl || !keptListEl) return;
    const list = Array.isArray(items) ? items.slice(0, BROWSER_KEPT_CAP) : [];
    if (list.length === 0) {
      keptEmptyEl.hidden = false;
      keptListEl.hidden = true;
      if (typeof keptListEl.replaceChildren === "function") {
        keptListEl.replaceChildren();
      }
      return;
    }

    keptEmptyEl.hidden = true;
    keptListEl.hidden = false;

    const rows = [];
    for (let i = 0; i < list.length; i++) {
      const item = list[i] && typeof list[i] === "object" ? list[i] : {};
      const name = typeof item.name === "string" ? item.name : "";
      const row = document.createElement("li");
      row.className = "kept-row";

      const tag = document.createElement("span");
      tag.className = "kept-tag";
      tag.textContent = "Browser";

      const main = document.createElement("div");
      main.className = "kept-main";

      const nameEl = document.createElement("span");
      nameEl.className = "kept-name";
      nameEl.textContent = name;
      nameEl.title = name;

      const reasonEl = document.createElement("span");
      reasonEl.className = "kept-reason";
      reasonEl.textContent = keptReasonLabel(item.reason);

      main.appendChild(nameEl);
      main.appendChild(reasonEl);
      row.appendChild(tag);
      row.appendChild(main);
      rows.push(row);
    }

    if (typeof keptListEl.replaceChildren === "function") {
      keptListEl.replaceChildren(...rows);
    }
  }

  function applyPopupState(state) {
    if (!state || typeof state !== "object") return;
    if (versionBadge && state.version) {
      versionBadge.textContent = "v" + state.version;
    }
    renderPaused(!!state.paused);
    if (cookiesBtn) {
      cookiesBtn.hidden = !(state.hasCookiesPermission === false);
    }
    if (currentSiteHost && !siteRequestInFlight) {
      currentSiteMode = deriveSiteMode(currentSiteHost, state);
    }
    renderSiteControls();
  }

  async function refreshPopupState() {
    const state = await sendRuntime({
      type: "gannet-popup-state",
      tabId: activeTab && typeof activeTab.id === "number" ? activeTab.id : -1,
      url: activeTab && typeof activeTab.url === "string" ? activeTab.url : ""
    });
    if (state && typeof state === "object") {
      applyPopupState(state);
    }
    return state;
  }

  async function refreshBrowserKept() {
    const reply = await sendRuntime({ type: "gannet-browser-kept" });
    if (reply && reply.ok && Array.isArray(reply.items)) {
      renderBrowserKept(reply.items);
    } else if (reply && Array.isArray(reply.items)) {
      renderBrowserKept(reply.items);
    } else {
      renderBrowserKept([]);
    }
    return reply;
  }

  function setSettingsOpen(open) {
    if (!settingsPanel || !settingsBtn) return;
    const isOpen = !!open;
    settingsPanel.hidden = !isOpen;
    settingsBtn.setAttribute("aria-expanded", String(isOpen));
  }

  async function selectSiteMode(decision) {
    if (!currentSiteHost || siteRequestInFlight) return;
    if (decision !== "use-gannet" && decision !== "browser-until-restart" && decision !== "always-browser") {
      return;
    }
    if (decision === currentSiteMode) return;

    const previousMode = currentSiteMode;
    siteRequestInFlight = true;
    renderSiteControls();

    const reply = await sendRuntime({
      type: "gannet-site-rule",
      site: currentSiteHost,
      decision
    });

    siteRequestInFlight = false;

    if (reply && reply.ok === true) {
      let nextMode = "use-gannet";
      if (reply.sessionOverride === true) {
        nextMode = "browser-until-restart";
      } else if (reply.blocked === true) {
        nextMode = "always-browser";
      }
      currentSiteMode = nextMode;
      if (nextMode !== "browser-until-restart") {
        siteRuleUnsupported = false;
      }
      renderSiteControls();
      showFeedback(SITE_FEEDBACK[nextMode] || "Site rule updated.");
      return;
    }

    currentSiteMode = previousMode;
    renderSiteControls();

    const errText = reply && typeof reply.error === "string" ? reply.error : "";
    if ((reply && reply.unsupported === true) || errText === "ERR_UNSUPPORTED_MESSAGE_TYPE") {
      siteRuleUnsupported = true;
      renderUpdateNotice(true);
      renderSiteHint();
      showFeedback("Update Gannet app to control sites.", "error");
    } else if ((reply && reply.connected === false) || /not running/i.test(errText)) {
      showFeedback("Start Gannet to change site rules.", "error");
    } else if (errText === "ERR_INVALID_PAYLOAD") {
      showFeedback("This site name is not valid.", "error");
    } else {
      showFeedback("Could not update site rule.", "error");
    }
  }

  function handleSiteRadioKeydown(index, ev) {
    if (!ev || !currentSiteHost || siteRequestInFlight) return;
    const key = ev.key;
    let nextIndex = -1;
    if (key === "ArrowRight" || key === "ArrowDown") {
      nextIndex = (index + 1) % siteRadioEls.length;
    } else if (key === "ArrowLeft" || key === "ArrowUp") {
      nextIndex = (index + siteRadioEls.length - 1) % siteRadioEls.length;
    } else if (key === "Home") {
      nextIndex = 0;
    } else if (key === "End") {
      nextIndex = siteRadioEls.length - 1;
    } else {
      return;
    }
    if (typeof ev.preventDefault === "function") ev.preventDefault();
    const target = siteRadioEls[nextIndex];
    if (!target) return;
    if (target.el && typeof target.el.focus === "function") {
      target.el.focus();
    }
    void selectSiteMode(target.decision);
  }

  function connectStatusPort() {
    if (statusPort) return;
    if (typeof chrome === "undefined" || !chrome.runtime || typeof chrome.runtime.connect !== "function") {
      return;
    }
    try {
      const port = chrome.runtime.connect({ name: "gannet-popup" });
      if (!port) return;
      statusPort = port;
      if (port.onMessage && typeof port.onMessage.addListener === "function") {
        port.onMessage.addListener((msg) => {
          if (msg && msg.type === "gannet-status-update") {
            renderStatus(msg.status);
          }
        });
      }
      if (port.onDisconnect && typeof port.onDisconnect.addListener === "function") {
        port.onDisconnect.addListener(() => {
          if (chrome.runtime && chrome.runtime.lastError) {
            void chrome.runtime.lastError;
          }
          if (statusPort === port) statusPort = null;
        });
      }
    } catch (_) {
      statusPort = null;
    }
  }

  async function init() {
    let tabs = [];
    try {
      if (typeof chrome !== "undefined" && chrome.tabs && typeof chrome.tabs.query === "function") {
        tabs = await chrome.tabs.query({ active: true, currentWindow: true });
      }
    } catch (_) {}
    activeTab = Array.isArray(tabs) && tabs[0] ? tabs[0] : null;
    currentSiteHost = extractTabHost(activeTab && typeof activeTab.url === "string" ? activeTab.url : "");
    renderSiteControls();

    const [state] = await Promise.all([
      refreshPopupState(),
      refreshBrowserKept()
    ]);

    const initialConnected = !!(state && state.connected);
    if (!hasPortStatus) {
      lastConnected = initialConnected;
      applyConnectionBasics(initialConnected);
    }
    initialized = true;
    connectStatusPort();
  }

  if (openAppBtn) {
    openAppBtn.addEventListener("click", async () => {
      openAppBtn.disabled = true;
      const reply = await sendRuntime({ type: "gannet-show-app" });
      openAppBtn.disabled = false;
      if (reply && reply.ok) {
        applyConnectionBasics(true);
        showFeedback("Gannet is ready.");
      } else {
        applyConnectionBasics(false);
        showFeedback((reply && reply.error) || "Could not start Gannet.", "error");
      }
    });
  }

  if (settingsBtn) {
    settingsBtn.addEventListener("click", () => {
      const open = !!(settingsPanel && settingsPanel.hidden);
      setSettingsOpen(open);
    });
  }

  if (settingsPanel) {
    settingsPanel.addEventListener("keydown", (ev) => {
      if (ev && ev.key === "Escape" && !settingsPanel.hidden) {
        if (typeof ev.preventDefault === "function") ev.preventDefault();
        setSettingsOpen(false);
        if (settingsBtn && typeof settingsBtn.focus === "function") {
          settingsBtn.focus();
        }
      }
    });
  }

  for (let i = 0; i < siteRadioEls.length; i++) {
    const entry = siteRadioEls[i];
    if (!entry.el) continue;
    entry.el.addEventListener("click", () => {
      void selectSiteMode(entry.decision);
    });
    entry.el.addEventListener("keydown", (ev) => {
      handleSiteRadioKeydown(i, ev);
    });
  }

  if (pauseToggle) {
    pauseToggle.addEventListener("click", async () => {
      const nextPaused = !isPaused;
      pauseToggle.disabled = true;
      const reply = await sendRuntime({ type: "gannet-set-paused", paused: nextPaused });
      pauseToggle.disabled = false;
      if (reply && reply.ok) {
        renderPaused(reply.paused);
        showFeedback(reply.paused ? "Auto-capture paused for this browser." : "Auto-capture resumed.", reply.paused ? "warn" : "ok");
      } else {
        showFeedback("Could not update capture state.", "error");
      }
    });
  }

  if (cookiesBtn) {
    cookiesBtn.addEventListener("click", async () => {
      const reply = await sendRuntime({ type: "gannet-request-auth-permission" });
      if (reply && reply.granted) {
        cookiesBtn.hidden = true;
        showFeedback("Site cookie access enabled for authenticated downloads.");
      } else {
        showFeedback("Cookie permission was not granted.", "warn");
      }
    });
  }

  if (refreshRulesBtn) {
    refreshRulesBtn.addEventListener("click", async () => {
      refreshRulesBtn.disabled = true;
      const reply = await sendRuntime({ type: "gannet-refresh-config" });
      refreshRulesBtn.disabled = false;
      if (reply && reply.ok) {
        if (currentSiteHost && !siteRequestInFlight && (Array.isArray(reply.excludedSites) || Array.isArray(reply.sessionBrowserSites))) {
          currentSiteMode = deriveSiteMode(currentSiteHost, reply);
          renderSiteControls();
        }
        showFeedback("Synced rules & keys from Gannet settings.");
      } else {
        showFeedback("Using cached rules (Gannet unreachable).", "warn");
      }
    });
  }

  function syncActionIconTheme() {
    try {
      const isLight = !!(typeof window !== "undefined" && window.matchMedia && window.matchMedia("(prefers-color-scheme: light)").matches);
      if (typeof chrome !== "undefined" && chrome && chrome.action && typeof chrome.action.setIcon === "function") {
        chrome.action.setIcon({
          path: isLight
            ? { 16: "icons/icon-light-16.png", 32: "icons/icon-light-32.png", 48: "icons/icon-light-48.png" }
            : { 16: "icons/icon16.png", 32: "icons/icon32.png", 48: "icons/icon48.png" }
        });
      }
    } catch (_) {
      // Ignore outside browser extension runtime.
    }
  }

  syncActionIconTheme();
  void init();
})();
