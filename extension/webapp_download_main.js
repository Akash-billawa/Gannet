// Injected into web applications (e.g. Telegram Web, Mega) in the MAIN world
// at document_start.
// 1. Disables showSaveFilePicker so web apps fall back to anchor/iframe downloads.
// 2. Intercepts Service Worker download streams (e.g. Telegram Web K /k/d/*,
//    Telegram Web A /a/download/*) and <a download href="blob:..."> triggers
//    in-page via fetch() BEFORE Chrome starts an uncontrolled browser download
//    or pops up Brave's "Save As" dialog, piping chunks cleanly to ReaDM.
(function () {
  "use strict";
  const VERSION = 2;
  if (window.__readmWebappMainVersion === VERSION) return;
  try {
    const h = (location && location.hostname || "").toLowerCase();
    if (h.includes("whatsapp.com") || h.includes("whatsapp.net")) return;
  } catch (_) {
    return;
  }
  window.__readmWebappMainVersion = VERSION;

  // 1. Disable showSaveFilePicker so webapps fall back to standard downloads
  try {
    delete window.showSaveFilePicker;
    if (typeof Window !== "undefined" && Window.prototype) {
      delete Window.prototype.showSaveFilePicker;
    }
  } catch (_) {}
  try {
    if ("showSaveFilePicker" in window) {
      Object.defineProperty(window, "showSaveFilePicker", {
        get() { return undefined; },
        set() {},
        configurable: true
      });
    }
  } catch (_) {}

  // Save clean native references once across extension reloads/re-injections
  const nativeStore = window.__readmNative || (window.__readmNative = {
    fetch: typeof window.fetch === "function" ? window.fetch.bind(window) : null,
    revokeObjectURL: typeof URL !== "undefined" && typeof URL.revokeObjectURL === "function"
      ? URL.revokeObjectURL.bind(URL)
      : null,
    iframeSrcDesc: typeof HTMLIFrameElement !== "undefined"
      ? Object.getOwnPropertyDescriptor(HTMLIFrameElement.prototype, "src")
      : null,
    setAttribute: typeof Element !== "undefined" ? Element.prototype.setAttribute : null,
    anchorClick: typeof HTMLAnchorElement !== "undefined" ? HTMLAnchorElement.prototype.click : null,
    anchorDispatch: typeof HTMLAnchorElement !== "undefined" ? HTMLAnchorElement.prototype.dispatchEvent : null,
    windowOpen: typeof window.open === "function" ? window.open.bind(window) : null
  });

  if (!nativeStore.fetch) return;

  function isTelegramHost() {
    try {
      const h = (location && location.hostname || "").toLowerCase();
      return /(?:^|\.)(?:telegram\.org|telesco\.pe)$/i.test(h);
    } catch (_) {
      return false;
    }
  }

  function resolveAbsUrl(raw) {
    try {
      if (!raw || typeof raw !== "string") return "";
      const s = raw.trim();
      if (!s) return "";
      if (s.startsWith("blob:") || s.startsWith("filesystem:")) return s;
      return new URL(s, (document && document.baseURI) || location.href).href;
    } catch (_) {
      return "";
    }
  }

  function isTelegramSwDownloadUrl(absUrl) {
    try {
      if (!absUrl || !/^https?:/i.test(absUrl)) return false;
      const u = new URL(absUrl);
      if (!/(?:^|\.)(?:telegram\.org|telesco\.pe)$/i.test(u.hostname)) return false;
      return /\/(?:[a-z]+\/)?(?:d|download)\/[^/?#]+/i.test(u.pathname);
    } catch (_) {
      return false;
    }
  }

  function parseContentDispositionName(header) {
    if (!header || typeof header !== "string") return "";
    try {
      const starMatch = /filename\*\s*=\s*(?:UTF-8|utf-8)?''([^;]+)/i.exec(header);
      if (starMatch && starMatch[1]) {
        return decodeURIComponent(starMatch[1].trim().replace(/^["']|["']$/g, ""));
      }
      const qMatch = /filename\s*=\s*"([^"]+)"/i.exec(header) || /filename\s*=\s*([^;\s]+)/i.exec(header);
      if (qMatch && qMatch[1]) {
        return qMatch[1].trim().replace(/^["']|["']$/g, "");
      }
    } catch (_) {}
    return "";
  }

  // Defer blob URL revocation while ReaDM reads the stream
  const heldBlobs = new Map();
  function holdBlob(url) {
    if (!url || !url.startsWith("blob:")) return;
    const prev = heldBlobs.get(url);
    if (prev) {
      prev.count += 1;
      clearTimeout(prev.timer);
      prev.timer = setTimeout(() => forceReleaseBlob(url), 15000);
    } else {
      heldBlobs.set(url, {
        count: 1,
        revokedRequested: false,
        timer: setTimeout(() => forceReleaseBlob(url), 15000)
      });
    }
  }

  function forceReleaseBlob(url) {
    const entry = heldBlobs.get(url);
    if (!entry) return;
    clearTimeout(entry.timer);
    heldBlobs.delete(url);
    if (entry.revokedRequested && nativeStore.revokeObjectURL) {
      try { nativeStore.revokeObjectURL(url); } catch (_) {}
    }
  }

  function releaseHeldBlob(url) {
    const entry = heldBlobs.get(url);
    if (!entry) return;
    entry.count -= 1;
    if (entry.count <= 0) {
      forceReleaseBlob(url);
    }
  }

  if (nativeStore.revokeObjectURL) {
    URL.revokeObjectURL = function (url) {
      const s = typeof url === "string" ? url : "";
      const entry = heldBlobs.get(s);
      if (entry) {
        entry.revokedRequested = true;
        return;
      }
      return nativeStore.revokeObjectURL(url);
    };
  }

  // Pending open / chunk ack promises coordinated with isolated content script (takeover.js)
  const pendingOpen = new Map();
  const pendingAck = new Map();

  if (window.__readmCtrlListener) {
    try { window.removeEventListener("message", window.__readmCtrlListener); } catch (_) {}
  }
  window.__readmCtrlListener = (event) => {
    if (event.source !== window || !event.data || !event.data.__readmStreamCtrl) return;
    const msg = event.data;
    if (msg.__readmStreamCtrl === "opened") {
      const fn = pendingOpen.get(msg.id);
      if (fn) {
        pendingOpen.delete(msg.id);
        fn(!!msg.ok);
      }
    } else if (msg.__readmStreamCtrl === "ack") {
      const fn = pendingAck.get(msg.id);
      if (fn) {
        pendingAck.delete(msg.id);
        fn(!!msg.ok);
      }
    }
  };
  window.addEventListener("message", window.__readmCtrlListener);

  function waitOpen(id, timeoutMs) {
    return new Promise((resolve) => {
      const timer = setTimeout(() => {
        pendingOpen.delete(id);
        resolve(false);
      }, timeoutMs);
      pendingOpen.set(id, (ok) => {
        clearTimeout(timer);
        resolve(ok);
      });
    });
  }

  function waitAck(id, timeoutMs) {
    return new Promise((resolve) => {
      const timer = setTimeout(() => {
        pendingAck.delete(id);
        resolve(false);
      }, timeoutMs);
      pendingAck.set(id, (ok) => {
        clearTimeout(timer);
        resolve(ok);
      });
    });
  }

  const MAX_CHUNK_BYTES = 512 * 1024;
  const recentUrls = new Map();

  function markRecent(absUrl) {
    const now = Date.now();
    for (const [k, t] of recentUrls) {
      if (now - t > 2000) recentUrls.delete(k);
    }
    const prev = recentUrls.get(absUrl);
    if (prev && now - prev < 600) return false;
    recentUrls.set(absUrl, now);
    return true;
  }

  async function sendChunkBuffer(id, slice) {
    const ackPromise = waitAck(id, 30000);
    window.postMessage({ __readmStream: "chunk", id, buf: slice.buffer }, "*", [slice.buffer]);
    return await ackPromise;
  }

  function openFilesystemFile(absUrl) {
    return new Promise((resolve, reject) => {
      const resolver = window.webkitResolveLocalFileSystemURL || window.resolveLocalFileSystemURL;
      if (typeof resolver !== "function") {
        reject(new Error("resolveLocalFileSystemURL unavailable"));
        return;
      }
      resolver(absUrl, (entry) => {
        if (!entry || typeof entry.file !== "function") {
          reject(new Error("not a file entry"));
          return;
        }
        entry.file(resolve, reject);
      }, reject);
    });
  }

  async function pumpReadableStreamToReaDM(reader, id, cleanup) {
    let streamError = null;
    try {
      while (true) {
        const { done, value } = await reader.read();
        if (done) break;
        if (!value || value.byteLength === 0) continue;

        let offset = 0;
        while (offset < value.byteLength) {
          const end = Math.min(offset + MAX_CHUNK_BYTES, value.byteLength);
          const slice = value.slice(offset, end);
          const ackOk = await sendChunkBuffer(id, slice);
          if (!ackOk) {
            try { await reader.cancel(); } catch (_) {}
            return;
          }
          offset = end;
        }
      }
    } catch (err) {
      streamError = err && err.message ? String(err.message) : "stream read error";
    } finally {
      if (typeof cleanup === "function") cleanup();
    }

    window.postMessage({ __readmStream: "finish", id, error: streamError }, "*");
  }

  async function interceptStreamDownload(absUrl, suggestedName, fallbackFn) {
    const isBlob = absUrl.startsWith("blob:");
    const isFs = absUrl.startsWith("filesystem:");
    if (isBlob) holdBlob(absUrl);

    let reader = null;
    let finalName = suggestedName || (isTelegramHost() ? "telegram_file" : "download");
    let fileSize = 0;
    let mime = "";

    if (isFs) {
      try {
        const file = await openFilesystemFile(absUrl);
        if (!file || typeof file.stream !== "function") {
          if (typeof fallbackFn === "function") fallbackFn();
          return;
        }
        finalName = suggestedName || file.name || "download";
        fileSize = Number.isFinite(file.size) && file.size > 0 ? file.size : 0;
        mime = (file.type || "").split(";")[0].trim();
        reader = file.stream().getReader();
      } catch (_) {
        if (typeof fallbackFn === "function") fallbackFn();
        return;
      }
    } else {
      let resp;
      try {
        resp = await nativeStore.fetch(absUrl, { credentials: "same-origin" });
        if (!resp || !resp.ok || !resp.body) {
          if (isBlob) releaseHeldBlob(absUrl);
          if (typeof fallbackFn === "function") fallbackFn();
          return;
        }
      } catch (_) {
        if (isBlob) releaseHeldBlob(absUrl);
        if (typeof fallbackFn === "function") fallbackFn();
        return;
      }

      const cdName = parseContentDispositionName(resp.headers.get("Content-Disposition"));
      finalName = cdName || suggestedName || (isTelegramHost() ? "telegram_file" : "download");
      const clRaw = Number(resp.headers.get("Content-Length"));
      fileSize = Number.isFinite(clRaw) && clRaw > 0 ? clRaw : 0;
      mime = (resp.headers.get("Content-Type") || "").split(";")[0].trim();
      reader = resp.body.getReader();
    }

    const id = "cs_" + Math.random().toString(36).slice(2) + "_" + Date.now();
    const openPromise = waitOpen(id, 5000);
    window.postMessage({
      __readmStream: "open",
      id,
      url: absUrl,
      name: finalName,
      fileSize,
      mime,
      referrer: location.href
    }, "*");

    const ok = await openPromise;
    if (!ok) {
      try { await reader.cancel(); } catch (_) {}
      if (typeof fallbackFn === "function" && (isBlob || isFs)) {
        fallbackFn();
      }
      if (isBlob) releaseHeldBlob(absUrl);
      return;
    }

    await pumpReadableStreamToReaDM(reader, id, () => {
      if (isBlob) releaseHeldBlob(absUrl);
    });
  }

  function tryInterceptAnchor(anchor, fallbackFn) {
    if (!anchor || anchor.__readmBypassClick) return false;
    const rawHref = (typeof anchor.getAttribute === "function" && anchor.getAttribute("href")) || anchor.href || "";
    const absUrl = resolveAbsUrl(rawHref);
    if (!absUrl) return false;

    const hasDownload = typeof anchor.hasAttribute === "function" && anchor.hasAttribute("download");
    const isBlobDownload = absUrl.startsWith("blob:") && (hasDownload || isTelegramHost());
    const isFsDownload = absUrl.startsWith("filesystem:") && hasDownload;
    const isTgSw = isTelegramSwDownloadUrl(absUrl);
    if (!isBlobDownload && !isFsDownload && !isTgSw) return false;

    if (!markRecent(absUrl)) return true; // already intercepted

    const suggested = (typeof anchor.getAttribute === "function" && anchor.getAttribute("download")) || anchor.download || "";
    void interceptStreamDownload(absUrl, suggested, fallbackFn);
    return true;
  }

  // 2. Intercept hidden download iframes (Telegram Web K ServiceWorker d/<id>)
  if (nativeStore.iframeSrcDesc && nativeStore.iframeSrcDesc.set) {
    try {
      Object.defineProperty(HTMLIFrameElement.prototype, "src", {
        configurable: true,
        enumerable: nativeStore.iframeSrcDesc.enumerable,
        get: nativeStore.iframeSrcDesc.get,
        set(value) {
          const absUrl = resolveAbsUrl(String(value || ""));
          if (isTelegramSwDownloadUrl(absUrl)) {
            if (markRecent(absUrl)) {
              void interceptStreamDownload(absUrl, "", () => {
                nativeStore.iframeSrcDesc.set.call(this, value);
              });
            }
            return;
          }
          nativeStore.iframeSrcDesc.set.call(this, value);
        }
      });
    } catch (_) {}
  }

  if (nativeStore.setAttribute) {
    Element.prototype.setAttribute = function (name, value) {
      if (this instanceof HTMLIFrameElement && String(name).toLowerCase() === "src") {
        const absUrl = resolveAbsUrl(String(value || ""));
        if (isTelegramSwDownloadUrl(absUrl)) {
          if (markRecent(absUrl)) {
            void interceptStreamDownload(absUrl, "", () => {
              nativeStore.setAttribute.call(this, name, value);
            });
          }
          return;
        }
      }
      return nativeStore.setAttribute.call(this, name, value);
    };
  }

  // 3. Intercept anchor downloads (detached a.click(), dispatchEvent, & user click)
  if (nativeStore.anchorClick) {
    HTMLAnchorElement.prototype.click = function () {
      if (tryInterceptAnchor(this, () => {
        this.__readmBypassClick = true;
        try { nativeStore.anchorClick.call(this); } finally { this.__readmBypassClick = false; }
      })) {
        return;
      }
      return nativeStore.anchorClick.call(this);
    };
  }

  if (nativeStore.anchorDispatch) {
    HTMLAnchorElement.prototype.dispatchEvent = function (event) {
      if (event && event.type === "click" && tryInterceptAnchor(this, () => {
        this.__readmBypassClick = true;
        try { nativeStore.anchorDispatch.call(this, event); } finally { this.__readmBypassClick = false; }
      })) {
        return true;
      }
      return nativeStore.anchorDispatch.call(this, event);
    };
  }

  if (window.__readmAnchorClickCapture) {
    try { window.removeEventListener("click", window.__readmAnchorClickCapture, true); } catch (_) {}
  }
  window.__readmAnchorClickCapture = (event) => {
    try {
      let node = event.target;
      if (node && node.nodeType === Node.TEXT_NODE) node = node.parentElement;
      const anchor = node && node.closest ? node.closest("a[href]") : null;
      if (!anchor) return;
      if (tryInterceptAnchor(anchor, () => {
        anchor.__readmBypassClick = true;
        try {
          if (nativeStore.anchorClick) nativeStore.anchorClick.call(anchor);
        } finally {
          anchor.__readmBypassClick = false;
        }
      })) {
        event.preventDefault();
        event.stopPropagation();
        event.stopImmediatePropagation();
      }
    } catch (_) {}
  };
  window.addEventListener("click", window.__readmAnchorClickCapture, true);

  // 4. Intercept window.open fallback on Telegram ServiceWorker routes
  if (nativeStore.windowOpen) {
    window.open = function (url, target, features) {
      const absUrl = resolveAbsUrl(typeof url === "string" ? url : "");
      if (isTelegramSwDownloadUrl(absUrl)) {
        if (markRecent(absUrl)) {
          void interceptStreamDownload(absUrl, "", () => {
            nativeStore.windowOpen(url, target, features);
          });
        }
        return null;
      }
      return nativeStore.windowOpen(url, target, features);
    };
  }
})();
