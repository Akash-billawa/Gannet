(() => {
  "use strict";

  const statusDot = document.getElementById("status-dot");
  const statusText = document.getElementById("status-text");
  const versionBadge = document.getElementById("version-badge");
  const openAppBtn = document.getElementById("open-app-btn");
  const pauseToggle = document.getElementById("pause-toggle");
  const captureSubtext = document.getElementById("capture-subtext");
  const feedbackBar = document.getElementById("feedback-bar");
  const cookiesBtn = document.getElementById("cookies-btn");
  const refreshRulesBtn = document.getElementById("refresh-rules-btn");

  let activeTab = null;
  let isPaused = false;

  function friendlyError(err) {
    const raw = err && err.message ? String(err.message) : String(err || "");
    if (/message port closed|native messaging host not found|specified native messaging host/i.test(raw)) {
      return "Gannet is not running — click Launch App.";
    }
    if (/could not establish connection|receiving end does not exist/i.test(raw)) {
      return "Gannet extension is busy — try again.";
    }
    if (/extension context invalidated/i.test(raw)) {
      return "Extension reloaded — try again.";
    }
    return raw ? raw.slice(0, 160) : "Gannet is not running — click Launch App.";
  }

  function showFeedback(text, tone = "ok") {
    if (!text) {
      feedbackBar.hidden = true;
      return;
    }
    feedbackBar.textContent = tone === "error" ? friendlyError(text) : text;
    feedbackBar.className = "feedback" + (tone === "error" ? " is-error" : (tone === "warn" ? " is-warn" : ""));
    feedbackBar.hidden = false;
  }

  function sendRuntime(message) {
    return new Promise((resolve) => {
      try {
        chrome.runtime.sendMessage(message, (reply) => {
          if (chrome.runtime.lastError) {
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

  function renderStatus(connected) {
    statusDot.className = "status-dot " + (connected ? "status-online" : "status-offline");
    statusText.textContent = connected ? "Gannet is running" : "Gannet is not running";
    openAppBtn.textContent = connected ? "Open App" : "Launch App";
  }

  function renderPaused(paused) {
    isPaused = !!paused;
    pauseToggle.setAttribute("aria-checked", String(!isPaused));
    if (isPaused) {
      captureSubtext.textContent = "Paused — Alt/Ctrl+click still forces links";
      captureSubtext.classList.add("is-paused");
    } else {
      captureSubtext.textContent = "Intercepting links & browser downloads";
      captureSubtext.classList.remove("is-paused");
    }
  }

  async function init() {
    let tabs = [];
    try {
      tabs = await chrome.tabs.query({ active: true, currentWindow: true });
    } catch (_) {}
    activeTab = Array.isArray(tabs) && tabs[0] ? tabs[0] : null;

    const state = await sendRuntime({
      type: "gannet-popup-state",
      tabId: activeTab && typeof activeTab.id === "number" ? activeTab.id : -1,
      url: activeTab && typeof activeTab.url === "string" ? activeTab.url : ""
    });

    if (state && state.version) {
      versionBadge.textContent = "v" + state.version;
    }
    renderStatus(!!(state && state.connected));
    renderPaused(!!(state && state.paused));
    cookiesBtn.hidden = !(state && state.hasCookiesPermission === false);
  }

  openAppBtn.addEventListener("click", async () => {
    openAppBtn.disabled = true;
    const reply = await sendRuntime({ type: "gannet-show-app" });
    openAppBtn.disabled = false;
    if (reply && reply.ok) {
      renderStatus(true);
      showFeedback("Gannet is ready.");
    } else {
      renderStatus(false);
      showFeedback((reply && reply.error) || "Could not launch Gannet.", "error");
    }
  });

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

  cookiesBtn.addEventListener("click", async () => {
    const reply = await sendRuntime({ type: "gannet-request-auth-permission" });
    if (reply && reply.granted) {
      cookiesBtn.hidden = true;
      showFeedback("Site cookie access enabled for authenticated downloads.");
    } else {
      showFeedback("Cookie permission was not granted.", "warn");
    }
  });

  refreshRulesBtn.addEventListener("click", async () => {
    refreshRulesBtn.disabled = true;
    const reply = await sendRuntime({ type: "gannet-refresh-config" });
    refreshRulesBtn.disabled = false;
    if (reply && reply.ok) {
      showFeedback("Synced rules & keys from Gannet settings.");
    } else {
      showFeedback("Using cached rules (Gannet unreachable).", "warn");
    }
  });

  function syncActionIconTheme() {
    try {
      const isLight = !!(typeof window !== "undefined" && window.matchMedia && window.matchMedia("(prefers-color-scheme: light)").matches);
      if (chrome && chrome.action && typeof chrome.action.setIcon === "function") {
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
