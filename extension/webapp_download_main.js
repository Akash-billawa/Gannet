// Injected into web applications (e.g. Telegram Web, Mega) in the MAIN world
// at document_start.
// 1. Disables showSaveFilePicker so web apps fall back to anchor/iframe downloads.
// 2. Intercepts Service Worker download streams (e.g. Telegram Web K /k/d/*,
//    Telegram Web A /a/download/*) and <a download href="blob:..."> triggers
//    in-page via fetch() BEFORE Chrome starts an uncontrolled browser download
//    or pops up Brave's "Save As" dialog, piping chunks cleanly to Gannet.
(function () {
  "use strict";
  function hostMatches(host, domain) {
    const h = String(host || "").trim().toLowerCase().replace(/\.$/, "");
    const d = String(domain || "").trim().toLowerCase();
    return !!h && !!d && (h === d || h.endsWith("." + d));
  }

  const VERSION = 3;
  const prevVersion = window.__gannetWebappMainVersion;
  if (prevVersion === VERSION) return;
  try {
    const h = (location && location.hostname || "").toLowerCase();
    if (hostMatches(h, "whatsapp.com") || hostMatches(h, "whatsapp.net")) return;
  } catch (_) {
    return;
  }
  window.__gannetWebappMainVersion = VERSION;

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
  const nativeStore = window.__gannetNative || (window.__gannetNative = {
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
    windowOpen: typeof window.open === "function" ? window.open.bind(window) : null,
    postMessage: typeof window.postMessage === "function" ? window.postMessage.bind(window) : null
  });

  function postToWindow(msg, transfer) {
    if (nativeStore.postMessage) {
      return transfer ? nativeStore.postMessage(msg, "*", transfer) : nativeStore.postMessage(msg, "*");
    }
    return transfer ? window.postMessage(msg, "*", transfer) : window.postMessage(msg, "*");
  }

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
      if (/\/(?:[a-z]+\/)?(?:d|download)\/[^/?#]+/i.test(u.pathname)) return true;
      if (/(?:^|\.)(?:web[akz]?\.telegram\.org|telegram\.org)$/i.test(u.hostname)
        && /\/(?:[a-z]+\/)?(?:stream|progressive)\/[^/?#]+/i.test(u.pathname)) {
        return true;
      }
      return false;
    } catch (_) {
      return false;
    }
  }

  function isTelegramRangeStreamUrl(absUrl) {
    try {
      if (!absUrl || !/^https?:/i.test(absUrl)) return false;
      const u = new URL(absUrl);
      if (!/(?:^|\.)(?:web[akz]?\.telegram\.org|telegram\.org)$/i.test(u.hostname)) return false;
      return /\/(?:[a-z]+\/)?(?:stream|progressive)\/[^/?#]+/i.test(u.pathname);
    } catch (_) {
      return false;
    }
  }

  function parseTelegramStreamInfo(absUrl) {
    try {
      const u = new URL(absUrl);
      if (!/(?:^|\.)telegram\.org$/i.test(u.hostname)) return null;
      if (!/\/(?:[a-z]+\/)?(?:stream|d|download|progressive)\//i.test(u.pathname)) return null;
      const seg = u.pathname.split("/").filter(Boolean).pop() || "";
      let decoded = seg;
      try { decoded = decodeURIComponent(seg); } catch (_) {}
      if (decoded.startsWith("{") && decoded.endsWith("}")) {
        const json = JSON.parse(decoded);
        if (json && typeof json === "object") {
          const fileName = typeof json.fileName === "string" ? json.fileName.trim() : "";
          const mimeType = typeof json.mimeType === "string" ? json.mimeType.split(";")[0].trim().toLowerCase() : "";
          const size = Number(json.size) > 0 ? Number(json.size) : 0;
          return { fileName, mimeType, size };
        }
      }
    } catch (_) {}
    return null;
  }

  function mimeToExtension(mime) {
    const m = String(mime || "").split(";")[0].trim().toLowerCase();
    const map = {
      "video/mp4": "mp4",
      "video/webm": "webm",
      "video/x-matroska": "mkv",
      "video/quicktime": "mov",
      "video/x-m4v": "m4v",
      "video/ogg": "ogv",
      "audio/mpeg": "mp3",
      "audio/mp4": "m4a",
      "audio/ogg": "ogg",
      "audio/opus": "opus",
      "audio/aac": "aac",
      "audio/wav": "wav",
      "audio/flac": "flac",
      "application/pdf": "pdf",
      "application/zip": "zip"
    };
    return map[m] || "";
  }

  function parseContentRange(header) {
    if (!header || typeof header !== "string") return null;
    const m = /bytes\s+(\d+)-(\d+)\/(\d+|\*)/i.exec(header);
    if (!m) return null;
    const start = Number(m[1]);
    const end = Number(m[2]);
    const total = m[3] === "*" ? 0 : Number(m[3]);
    if (!Number.isFinite(start) || !Number.isFinite(end) || end < start) return null;
    return { start, end, total: Number.isFinite(total) && total > 0 ? total : 0 };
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

  // Defer blob URL revocation while Gannet reads the stream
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

  if (window.__gannetCtrlListener) {
    try { window.removeEventListener("message", window.__gannetCtrlListener); } catch (_) {}
  }
  window.__gannetCtrlListener = (event) => {
    if (event.source !== window || !event.data) return;
    const msg = event.data;
    if (!msg.__gannetStreamCtrl && !msg.__gannetStreamTrigger) return;
    if (msg.__gannetStreamCtrl === "opened") {
      const fn = pendingOpen.get(msg.id);
      if (fn) {
        pendingOpen.delete(msg.id);
        fn(!!msg.ok);
      }
    } else if (msg.__gannetStreamCtrl === "ack") {
      const fn = pendingAck.get(msg.id);
      if (fn) {
        pendingAck.delete(msg.id);
        fn(!!msg.ok);
      }
    } else if (msg.__gannetStreamTrigger && typeof msg.__gannetStreamTrigger === "object") {
      const req = msg.__gannetStreamTrigger;
      const triggerId = typeof req.triggerId === "string" ? req.triggerId : "";
      const absUrl = resolveAbsUrl(typeof req.url === "string" ? req.url : "");
      const canHandle = absUrl && (absUrl.startsWith("blob:") || absUrl.startsWith("filesystem:") || isTelegramSwDownloadUrl(absUrl));
      if (!canHandle) {
        if (triggerId) {
          postToWindow({ __gannetStreamCtrl: "trigger-result", triggerId, ok: false, error: "Unsupported browser stream URL" });
        }
        return;
      }
      const suggested = typeof req.name === "string" ? req.name : "";
      void interceptStreamDownload(absUrl, suggested, null, (res) => {
        if (triggerId) {
          postToWindow({
            __gannetStreamCtrl: "trigger-result",
            triggerId,
            ok: !!(res && res.ok),
            name: (res && res.name) || "",
            error: (res && res.error) || ""
          });
        }
      });
    }
  };
  window.addEventListener("message", window.__gannetCtrlListener);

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

  const MAX_CHUNK_BYTES = 128 * 1024;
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

  function bytesToBase64(bytes) {
    if (typeof btoa !== "function" || !bytes || bytes.byteLength === 0) return "";
    const parts = [];
    const stride = 0x4000;
    for (let i = 0; i < bytes.byteLength; i += stride) {
      const sub = bytes.subarray(i, Math.min(i + stride, bytes.byteLength));
      parts.push(String.fromCharCode.apply(null, sub));
    }
    return btoa(parts.join(""));
  }

  async function sendChunkBuffer(id, slice) {
    const ackPromise = waitAck(id, 30000);
    if (typeof btoa === "function") {
      const b64 = bytesToBase64(slice);
      postToWindow({ __gannetStream: "chunk", id, b64 });
    } else {
      postToWindow({ __gannetStream: "chunk", id, buf: slice.buffer }, [slice.buffer]);
    }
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

  async function pumpReadableStreamToGannet(reader, id, cleanup, options) {
    const deferFinish = Boolean(options && options.deferFinish);
    let streamError = null;
    let cancelled = false;
    let bytes = 0;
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
            cancelled = true;
            try { await reader.cancel(); } catch (_) {}
            return { cancelled: true, error: null, bytes };
          }
          bytes += slice.byteLength;
          offset = end;
        }
      }
    } catch (err) {
      streamError = err && err.message ? String(err.message) : "stream read error";
    } finally {
      if (typeof cleanup === "function") cleanup();
    }

    if (!deferFinish || streamError) {
      postToWindow({ __gannetStream: "finish", id, error: streamError });
    }
    return { cancelled, error: streamError, bytes };
  }

  async function fetchInitialStreamResponse(absUrl) {
    if (isTelegramRangeStreamUrl(absUrl)) {
      try {
        const rangeResp = await nativeStore.fetch(absUrl, {
          credentials: "same-origin",
          headers: { Range: "bytes=0-" }
        });
        if (rangeResp && (rangeResp.ok || rangeResp.status === 206) && rangeResp.body) {
          return rangeResp;
        }
      } catch (_) {}
    }
    return await nativeStore.fetch(absUrl, { credentials: "same-origin" });
  }

  async function interceptStreamDownload(absUrl, suggestedName, fallbackFn, onStatus) {
    const reportStatus = typeof onStatus === "function" ? onStatus : () => {};
    const isBlob = absUrl.startsWith("blob:");
    const isFs = absUrl.startsWith("filesystem:");
    if (isBlob) holdBlob(absUrl);

    const tgInfo = parseTelegramStreamInfo(absUrl);
    let reader = null;
    let finalName = suggestedName || (tgInfo && tgInfo.fileName) || (isTelegramHost() ? "telegram_file" : "download");
    let fileSize = 0;
    let mime = "";
    let rangeInfo = null;
    let isInitial206 = false;

    if (isFs) {
      try {
        const file = await openFilesystemFile(absUrl);
        if (!file || typeof file.stream !== "function") {
          reportStatus({ ok: false, error: "Could not open filesystem stream" });
          if (typeof fallbackFn === "function") fallbackFn();
          return;
        }
        finalName = suggestedName || file.name || "download";
        fileSize = Number.isFinite(file.size) && file.size > 0 ? file.size : 0;
        mime = (file.type || "").split(";")[0].trim();
        reader = file.stream().getReader();
      } catch (_) {
        reportStatus({ ok: false, error: "Could not open filesystem stream" });
        if (typeof fallbackFn === "function") fallbackFn();
        return;
      }
    } else {
      let resp;
      try {
        resp = await fetchInitialStreamResponse(absUrl);
        if (!resp || (!resp.ok && resp.status !== 206) || !resp.body) {
          if (isBlob) releaseHeldBlob(absUrl);
          reportStatus({ ok: false, error: resp ? `HTTP ${resp.status}` : "Empty stream response" });
          if (typeof fallbackFn === "function") fallbackFn();
          return;
        }
      } catch (err) {
        if (isBlob) releaseHeldBlob(absUrl);
        reportStatus({ ok: false, error: (err && err.message) || "Stream fetch failed" });
        if (typeof fallbackFn === "function") fallbackFn();
        return;
      }

      const cdName = parseContentDispositionName(resp.headers.get("Content-Disposition"));
      mime = (resp.headers.get("Content-Type") || "").split(";")[0].trim() || (tgInfo && tgInfo.mimeType) || "";
      finalName = cdName || suggestedName || (tgInfo && tgInfo.fileName) || (isTelegramHost() ? "telegram_file" : "download");
      const extFromMime = mimeToExtension(mime);
      if (extFromMime && !/\.[a-z0-9]{1,10}$/i.test(finalName)) {
        finalName = `${finalName}.${extFromMime}`;
      }
      isInitial206 = resp.status === 206;
      rangeInfo = isInitial206 ? parseContentRange(resp.headers.get("Content-Range")) : null;
      const clRaw = Number(resp.headers.get("Content-Length"));
      fileSize = (rangeInfo && rangeInfo.total > 0)
        ? rangeInfo.total
        : ((Number.isFinite(clRaw) && clRaw > 0) ? clRaw : (tgInfo && tgInfo.size > 0 ? tgInfo.size : 0));
      reader = resp.body.getReader();
    }

    const id = "cs_" + Math.random().toString(36).slice(2) + "_" + Date.now();
    const openPromise = waitOpen(id, 5000);
    postToWindow({
      __gannetStream: "open",
      id,
      url: absUrl,
      name: finalName,
      fileSize,
      mime,
      referrer: location.href
    });

    const ok = await openPromise;
    if (!ok) {
      try { await reader.cancel(); } catch (_) {}
      if (typeof fallbackFn === "function") {
        fallbackFn();
      }
      if (isBlob) releaseHeldBlob(absUrl);
      reportStatus({ ok: false, error: "Native host not reachable" });
      return;
    }

    reportStatus({ ok: true, name: finalName });

    const totalSize = rangeInfo && rangeInfo.total > 0 ? rangeInfo.total : 0;
    const needsRangeLoop = isInitial206 && totalSize > 0 && rangeInfo && (rangeInfo.end + 1 < totalSize);
    const firstResult = await pumpReadableStreamToGannet(reader, id, () => {
      if (isBlob && !needsRangeLoop) releaseHeldBlob(absUrl);
    }, { deferFinish: needsRangeLoop });

    if (!needsRangeLoop || firstResult.cancelled || firstResult.error) {
      if (isBlob) releaseHeldBlob(absUrl);
      return;
    }

    let nextOffset = rangeInfo.end + 1;
    let loopError = null;
    try {
      while (nextOffset < totalSize) {
        const nextResp = await nativeStore.fetch(absUrl, {
          credentials: "same-origin",
          headers: { Range: `bytes=${nextOffset}-` }
        });
        if (!nextResp || (!nextResp.ok && nextResp.status !== 206) || !nextResp.body) {
          loopError = nextResp ? `HTTP ${nextResp.status}` : "Range fetch failed";
          break;
        }
        const nextRange = nextResp.status === 206
          ? parseContentRange(nextResp.headers.get("Content-Range"))
          : null;
        const nextReader = nextResp.body.getReader();
        const chunkRes = await pumpReadableStreamToGannet(nextReader, id, null, { deferFinish: true });
        if (chunkRes.cancelled) {
          return;
        }
        if (chunkRes.error) {
          loopError = chunkRes.error;
          break;
        }
        const advancedTo = nextRange && nextRange.end >= nextOffset
          ? nextRange.end + 1
          : (nextOffset + chunkRes.bytes);
        if (advancedTo <= nextOffset) {
          loopError = "Range stream stalled";
          break;
        }
        nextOffset = advancedTo;
      }
    } catch (err) {
      loopError = err && err.message ? String(err.message) : "Range stream error";
    } finally {
      if (isBlob) releaseHeldBlob(absUrl);
    }

    postToWindow({ __gannetStream: "finish", id, error: loopError });
  }

  function tryInterceptAnchor(anchor, fallbackFn) {
    if (!anchor || anchor.__gannetBypassClick) return false;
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
  // Only hook iframe src/setAttribute and window.open on Telegram hosts so unrelated
  // sites (e.g. React apps creating iframes) never have extension frames on DOM stacks.
  const onTelegramHost = isTelegramHost();
  if (prevVersion) {
    if (typeof Element !== "undefined" && nativeStore.setAttribute && Element.prototype.setAttribute !== nativeStore.setAttribute) {
      Element.prototype.setAttribute = nativeStore.setAttribute;
    }
    if (!onTelegramHost) {
      if (typeof HTMLIFrameElement !== "undefined" && nativeStore.iframeSrcDesc) {
        try {
          Object.defineProperty(HTMLIFrameElement.prototype, "src", nativeStore.iframeSrcDesc);
        } catch (_) {}
      }
      if (nativeStore.windowOpen) {
        window.open = nativeStore.windowOpen;
      }
    }
  }

  if (onTelegramHost) {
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

    if (typeof HTMLIFrameElement !== "undefined" && nativeStore.setAttribute) {
      HTMLIFrameElement.prototype.setAttribute = function (name, value) {
        if (String(name).toLowerCase() === "src") {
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
  }

  // 3. Intercept anchor downloads (detached a.click(), dispatchEvent, & user click)
  if (nativeStore.anchorClick) {
    HTMLAnchorElement.prototype.click = function () {
      if (tryInterceptAnchor(this, () => {
        this.__gannetBypassClick = true;
        try { nativeStore.anchorClick.call(this); } finally { this.__gannetBypassClick = false; }
      })) {
        return;
      }
      return nativeStore.anchorClick.call(this);
    };
  }

  if (nativeStore.anchorDispatch) {
    HTMLAnchorElement.prototype.dispatchEvent = function (event) {
      if (event && event.type === "click" && tryInterceptAnchor(this, () => {
        this.__gannetBypassClick = true;
        try { nativeStore.anchorDispatch.call(this, event); } finally { this.__gannetBypassClick = false; }
      })) {
        return true;
      }
      return nativeStore.anchorDispatch.call(this, event);
    };
  }

  if (window.__gannetAnchorClickCapture) {
    try { window.removeEventListener("click", window.__gannetAnchorClickCapture, true); } catch (_) {}
  }
  window.__gannetAnchorClickCapture = (event) => {
    try {
      let node = event.target;
      if (node && node.nodeType === Node.TEXT_NODE) node = node.parentElement;
      const anchor = node && node.closest ? node.closest("a[href]") : null;
      if (!anchor) return;
      if (tryInterceptAnchor(anchor, () => {
        anchor.__gannetBypassClick = true;
        try {
          if (nativeStore.anchorClick) nativeStore.anchorClick.call(anchor);
        } finally {
          anchor.__gannetBypassClick = false;
        }
      })) {
        event.preventDefault();
        event.stopPropagation();
        event.stopImmediatePropagation();
      }
    } catch (_) {}
  };
  window.addEventListener("click", window.__gannetAnchorClickCapture, true);

  // 4. Intercept window.open fallback on Telegram ServiceWorker routes
  if (onTelegramHost && nativeStore.windowOpen) {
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
