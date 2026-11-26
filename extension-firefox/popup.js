(() => {
  "use strict";

  const statusDot = document.getElementById("status-dot");
  const statusText = document.getElementById("status-text");
  const versionBadge = document.getElementById("version-badge");
  const openAppBtn = document.getElementById("open-app-btn");
  const pauseToggle = document.getElementById("pause-toggle");
  const captureSubtext = document.getElementById("capture-subtext");
  const tabHost = document.getElementById("tab-host");
  const sendPageBtn = document.getElementById("send-page-btn");
  const mediaCount = document.getElementById("media-count");
  const downloadAllBtn = document.getElementById("download-all-btn");
  const clearMediaBtn = document.getElementById("clear-media-btn");
  const mediaList = document.getElementById("media-list");
  const mediaEmpty = document.getElementById("media-empty");
  const feedbackBar = document.getElementById("feedback-bar");
  const cookiesBtn = document.getElementById("cookies-btn");
  const refreshRulesBtn = document.getElementById("refresh-rules-btn");

  let activeTab = null;
  let currentStreams = [];
  let isPaused = false;

  function showFeedback(text, tone = "ok") {
    if (!text) {
      feedbackBar.hidden = true;
      return;
    }
    feedbackBar.textContent = text;
    feedbackBar.className = "feedback" + (tone === "error" ? " is-error" : (tone === "warn" ? " is-warn" : ""));
    feedbackBar.hidden = false;
  }

  function formatBytes(bytes) {
    if (!Number.isFinite(bytes) || bytes <= 0) return "";
    const units = ["B", "KB", "MB", "GB"];
    let val = bytes;
    let idx = 0;
    while (val >= 1024 && idx < units.length - 1) {
      val /= 1024;
      idx++;
    }
    return (idx === 0 ? Math.round(val) : val.toFixed(1)) + " " + units[idx];
  }

  function sendRuntime(message) {
    return new Promise((resolve) => {
      try {
        chrome.runtime.sendMessage(message, (reply) => {
          if (chrome.runtime.lastError) {
            resolve({ ok: false, error: chrome.runtime.lastError.message || "Extension error" });
            return;
          }
          resolve(reply || { ok: false, error: "No response" });
        });
      } catch (err) {
        resolve({ ok: false, error: err && err.message ? err.message : String(err) });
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

  function renderTab(tab) {
    const url = tab && typeof tab.url === "string" ? tab.url : "";
    let parsed = null;
    try { parsed = new URL(url); } catch (_) {}
    const capturable = !!parsed && (parsed.protocol === "http:" || parsed.protocol === "https:");
    if (capturable) {
      tabHost.textContent = parsed.hostname;
      tabHost.title = url;
      sendPageBtn.disabled = false;
    } else {
      tabHost.textContent = parsed ? `${parsed.protocol.replace(":", "")} page (not capturable)` : "No active page";
      tabHost.title = "";
      sendPageBtn.disabled = true;
    }
  }

  function renderStreams(streams) {
    currentStreams = Array.isArray(streams) ? streams : [];
    mediaCount.textContent = String(currentStreams.length);
    mediaList.textContent = "";

    const hasItems = currentStreams.length > 0;
    mediaEmpty.hidden = hasItems;
    downloadAllBtn.hidden = !hasItems;
    clearMediaBtn.hidden = !hasItems;

    for (const item of currentStreams) {
      const li = document.createElement("li");
      li.className = "media-item";

      const info = document.createElement("div");
      info.className = "media-info";

      const name = document.createElement("div");
      name.className = "media-name";
      name.textContent = item.name || item.kind || "media";
      name.title = item.url || "";

      const meta = document.createElement("div");
      meta.className = "media-meta";

      const tag = document.createElement("span");
      tag.className = "media-tag";
      tag.textContent = (item.stream || item.kind || "file").toUpperCase();
      meta.appendChild(tag);

      const sizeText = formatBytes(item.size);
      if (sizeText) {
        const sizeSpan = document.createElement("span");
        sizeSpan.textContent = sizeText;
        meta.appendChild(sizeSpan);
      }

      info.appendChild(name);
      info.appendChild(meta);

      const dlBtn = document.createElement("button");
      dlBtn.className = "btn btn-secondary btn-sm";
      dlBtn.type = "button";
      dlBtn.textContent = "Download";
      dlBtn.addEventListener("click", async () => {
        dlBtn.disabled = true;
        const reply = await sendRuntime({
          type: "readm-media",
          items: [{
            url: item.url,
            name: item.name || "",
            kind: item.kind || "",
            stream: item.stream || "",
            referrer: (activeTab && activeTab.url) || ""
          }]
        });
        dlBtn.disabled = false;
        if (reply && reply.ok) {
          showFeedback(`Queued "${item.name || "media"}" in Gannet.`);
        } else {
          showFeedback((reply && reply.error) || "Could not send media to Gannet.", "error");
        }
      });

      li.appendChild(info);
      li.appendChild(dlBtn);
      mediaList.appendChild(li);
    }
  }

  async function init() {
    let tabs = [];
    try {
      tabs = await chrome.tabs.query({ active: true, currentWindow: true });
    } catch (_) {}
    activeTab = Array.isArray(tabs) && tabs[0] ? tabs[0] : null;
    renderTab(activeTab);

    const state = await sendRuntime({
      type: "readm-popup-state",
      tabId: activeTab && typeof activeTab.id === "number" ? activeTab.id : -1,
      url: activeTab && typeof activeTab.url === "string" ? activeTab.url : ""
    });

    if (state && state.version) {
      versionBadge.textContent = "v" + state.version;
    }
    renderStatus(!!(state && state.connected));
    renderPaused(!!(state && state.paused));
    renderStreams(state && state.streams);
    cookiesBtn.hidden = !(state && state.hasCookiesPermission === false);
  }

  openAppBtn.addEventListener("click", async () => {
    openAppBtn.disabled = true;
    const reply = await sendRuntime({ type: "readm-show-app" });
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
    const reply = await sendRuntime({ type: "readm-set-paused", paused: nextPaused });
    pauseToggle.disabled = false;
    if (reply && reply.ok) {
      renderPaused(reply.paused);
      showFeedback(reply.paused ? "Auto-capture paused for this browser." : "Auto-capture resumed.", reply.paused ? "warn" : "ok");
    } else {
      showFeedback("Could not update capture state.", "error");
    }
  });

  sendPageBtn.addEventListener("click", async () => {
    if (!activeTab || !activeTab.url) return;
    sendPageBtn.disabled = true;
    const reply = await sendRuntime({
      type: "readm-capture-tab",
      tabId: typeof activeTab.id === "number" ? activeTab.id : -1,
      url: activeTab.url,
      title: activeTab.title || ""
    });
    sendPageBtn.disabled = false;
    if (reply && reply.ok) {
      renderStatus(true);
      showFeedback("Page URL sent to Gannet.");
    } else {
      showFeedback((reply && reply.error) || "Failed to send URL to Gannet.", "error");
    }
  });

  downloadAllBtn.addEventListener("click", async () => {
    if (!currentStreams.length) return;
    downloadAllBtn.disabled = true;
    const refUrl = (activeTab && activeTab.url) || "";
    const reply = await sendRuntime({
      type: "readm-media",
      items: currentStreams.map((item) => ({
        url: item.url,
        name: item.name || "",
        kind: item.kind || "",
        stream: item.stream || "",
        referrer: refUrl
      }))
    });
    downloadAllBtn.disabled = false;
    if (reply && reply.ok) {
      showFeedback(`Queued ${currentStreams.length} item${currentStreams.length === 1 ? "" : "s"} in Gannet.`);
    } else {
      showFeedback((reply && reply.error) || "Could not send media batch.", "error");
    }
  });

  clearMediaBtn.addEventListener("click", async () => {
    const tabId = activeTab && typeof activeTab.id === "number" ? activeTab.id : -1;
    await sendRuntime({ type: "readm-streams-clear", tabId });
    renderStreams([]);
    showFeedback("Cleared detected media for this tab.");
  });

  cookiesBtn.addEventListener("click", async () => {
    const reply = await sendRuntime({ type: "readm-request-auth-permission" });
    if (reply && reply.granted) {
      cookiesBtn.hidden = true;
      showFeedback("Site cookie access enabled for authenticated downloads.");
    } else {
      showFeedback("Cookie permission was not granted.", "warn");
    }
  });

  refreshRulesBtn.addEventListener("click", async () => {
    refreshRulesBtn.disabled = true;
    const reply = await sendRuntime({ type: "readm-refresh-config" });
    refreshRulesBtn.disabled = false;
    if (reply && reply.ok) {
      showFeedback("Synced rules & keys from Gannet settings.");
    } else {
      showFeedback("Using cached rules (Gannet unreachable).", "warn");
    }
  });

  void init();
})();
