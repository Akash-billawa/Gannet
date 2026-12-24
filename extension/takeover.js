// Automatic link-download handoff. Runs at document_start in every frame so a
// trusted left-click on a downloadable link is offered to Gannet before the
// browser starts its own download. Options -> General -> Keys chooses the
// modifiers that force a capture (default Ctrl / Cmd) or pass the click to the
// browser (default Alt). The Options -> File types policy is fetched from the
// background worker so excluded types/sites are left alone.
// If the native host is unavailable the click falls back to normal navigation
// instead of losing the download.
(() => {
  if (window.__gannetTakeoverInstalled) return;
  window.__gannetTakeoverInstalled = true;

  function hostMatches(host, domain) {
    const h = String(host || "").trim().toLowerCase().replace(/\.$/, "");
    const d = String(domain || "").trim().toLowerCase();
    return !!h && !!d && (h === d || h.endsWith("." + d));
  }

  const isWhatsAppPage = (() => {
    try {
      const loc = typeof location !== "undefined" ? location : (typeof window !== "undefined" ? window.location : null);
      if (!loc) return false;
      const h = loc.hostname || (loc.href ? new URL(loc.href).hostname : "") || "";
      return hostMatches(h, "whatsapp.com") || hostMatches(h, "whatsapp.net");
    } catch (_) {
      return false;
    }
  })();
  if (isWhatsAppPage) return;

  const DEFAULT_TYPES = new Set([
    "mp4", "webm", "mkv", "mov", "m4v", "avi", "flv", "wmv", "ts", "ogv",
    "mp3", "m4a", "aac", "opus", "ogg", "oga", "wav", "flac", "wma",
    "srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc",
    "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "mobi", "azw3", "csv",
    "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "iso", "cab", "z",
    "exe", "msi", "msix", "appx", "apk", "xapk", "apkm", "dmg", "pkg", "deb", "rpm", "torrent",
    "jar", "bin", "img",
    "jpg", "jpeg", "png", "gif", "webp", "svg", "bmp", "ico", "tif", "tiff", "avif", "heic", "heif",
    "woff", "woff2", "ttf", "otf", "eot"
  ]);
  let captureTypes = DEFAULT_TYPES;
  let excludedSites = [];
  let excludedAddresses = [];
  let sessionBrowserSites = [];
  let capturePaused = false;
  // Options -> General -> Keys: the modifiers that force a capture or pass
  // the click to the browser. Fetched from the background worker; the compiled
  // defaults match the shell's defaults.
  let forceKey = "ctrl";
  let preventKey = "alt";
  const SpecialKeys = typeof globalThis.ReadmSpecialKeys !== "undefined"
    ? globalThis.ReadmSpecialKeys
    : null;

  function redactHost(raw) {
    try {
      const u = new URL(raw);
      return u.origin + u.pathname;
    } catch (_) {
      return "invalid-url";
    }
  }

  function keyDecision(event) {
    const modifiers = {
      ctrl: !!(event.ctrlKey || event.metaKey),
      shift: !!event.shiftKey,
      alt: !!event.altKey
    };
    if (SpecialKeys) {
      return SpecialKeys.decide(modifiers, forceKey, preventKey);
    }
    // The manifest always loads special-keys.js before takeover.js; this
    // fallback keeps the shipped defaults if the package is ever mixed.
    if (modifiers.alt) return "prevent";
    if (modifiers.ctrl) return "force";
    return "default";
  }
  // Google Drive's virus-scan warning page. The form action may point at
  // drive.google.com/uc, docs.google.com/uc, or drive.usercontent.google.com/
  // download; all of them resolve to the same usercontent endpoint.
  const DRIVE_HOSTS = new Set([
    "drive.google.com",
    "docs.google.com",
    "drive.usercontent.google.com"
  ]);
  let driveBypassUntil = 0;

  function normalizeType(raw) {
    const value = String(raw || "").trim().replace(/^[*\.]+/, "").toLowerCase();
    return /^[a-z0-9][a-z0-9+_-]{0,15}$/.test(value) ? value : "";
  }

  function extensionOf(rawUrl) {
    try {
      const parsed = new URL(rawUrl, location.href);
      let name = parsed.pathname.split("/").pop() || "";
      const query = name.search(/[?#]/);
      if (query >= 0) name = name.slice(0, query);
      const dot = name.lastIndexOf(".");
      return dot < 0 || dot === name.length - 1
        ? ""
        : normalizeType(name.slice(dot + 1));
    } catch (_) {
      return "";
    }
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
    let value = String(raw || "").trim().toLowerCase();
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

  function excludedTarget(rawUrl) {
    try {
      // Exclusions describe the download target, not the page hosting the link.
      const target = new URL(rawUrl, location.href);
      if (excludedSites.some((pattern) => siteMatches(pattern, target.hostname))) return true;
      if (sessionBrowserSites.some((pattern) => siteMatches(pattern, target.hostname))) return true;
      const href = target.href.toLowerCase();
      return excludedAddresses.some((pattern) =>
        pattern.includes("*") || pattern.includes("?")
          ? wildcardMatch(pattern, href) || wildcardMatch("*" + pattern + "*", href)
          : href.includes(pattern));
    } catch (_) {
      return false;
    }
  }

  function applyConfig(reply) {
    if (!reply || !reply.ok) return;
    if (Array.isArray(reply.fileTypes)) {
      captureTypes = new Set(reply.fileTypes.map(normalizeType).filter(Boolean));
    }
    excludedSites = Array.isArray(reply.excludedSites)
      ? reply.excludedSites.map((v) => String(v || "").trim().toLowerCase()).filter(Boolean)
      : [];
    excludedAddresses = Array.isArray(reply.excludedAddresses)
      ? reply.excludedAddresses.map((v) => String(v || "").trim().toLowerCase()).filter(Boolean)
      : [];
    sessionBrowserSites = Array.isArray(reply.sessionBrowserSites)
      ? reply.sessionBrowserSites.map((v) => String(v || "").trim().toLowerCase()).filter(Boolean)
      : [];
    if (typeof reply.paused === "boolean") {
      capturePaused = reply.paused;
    }
    if (SpecialKeys
        && (reply.forceCaptureKey !== undefined || reply.preventCaptureKey !== undefined)) {
      const resolved = SpecialKeys.resolve(
        reply.forceCaptureKey == null ? SpecialKeys.DEFAULT_FORCE : reply.forceCaptureKey,
        reply.preventCaptureKey == null ? SpecialKeys.DEFAULT_PREVENT : reply.preventCaptureKey);
      forceKey = resolved.force;
      preventKey = resolved.prevent;
    }
  }

  try {
    chrome.runtime.sendMessage({ type: "gannet-config-request" }, (reply) => {
      void chrome.runtime.lastError;
      applyConfig(reply);
    });
  } catch (_) {
    // Background unavailable; defaults keep ordinary link takeover working.
  }

  if (typeof chrome !== "undefined" && chrome.runtime && chrome.runtime.onMessage && typeof chrome.runtime.onMessage.addListener === "function") {
    const pendingTriggers = new Map();
    if (typeof window !== "undefined" && typeof window.addEventListener === "function") {
      window.addEventListener("message", (event) => {
        if (event.source !== window || !event.data || event.data.__gannetStreamCtrl !== "trigger-result") return;
        const fn = pendingTriggers.get(event.data.triggerId);
        if (fn) {
          pendingTriggers.delete(event.data.triggerId);
          fn({ ok: !!event.data.ok, name: event.data.name || "", error: event.data.error || "" });
        }
      });
    }

    function triggerStreamInPage(url, name) {
      return new Promise((resolve) => {
        if (typeof window === "undefined" || typeof window.postMessage !== "function") {
          resolve({ ok: false, error: "Page bridge unavailable" });
          return;
        }
        const triggerId = "trg_" + Math.random().toString(36).slice(2) + "_" + Date.now();
        const timer = setTimeout(() => {
          pendingTriggers.delete(triggerId);
          resolve({ ok: false, error: "Stream bridge timed out" });
        }, 8000);
        pendingTriggers.set(triggerId, (res) => {
          clearTimeout(timer);
          resolve(res);
        });
        window.postMessage({
          __gannetStreamTrigger: { triggerId, url, name: name || "" }
        }, "*");
      });
    }

    chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
      if (message && message.type === "gannet-paused-changed") {
        capturePaused = message.paused === true;
        return;
      }
      if (message && message.type === "gannet-session-sites-changed") {
        sessionBrowserSites = Array.isArray(message.sites)
          ? message.sites.map((v) => String(v || "").trim().toLowerCase()).filter(Boolean)
          : [];
        return;
      }
      if (message && message.type === "gannet-trigger-browser-stream") {
        // Only the top-level document handles tab-level triggers so subframes do not duplicate.
        const isTop = typeof window === "undefined" || typeof window.top === "undefined" || window === window.top;
        if (!isTop) return;
        const items = Array.isArray(message.items) ? message.items : [];
        if (!items.length) {
          sendResponse({ ok: false, error: "No stream items" });
          return false;
        }
        Promise.all(items.map((it) => triggerStreamInPage(it.url, it.name || ""))).then((results) => {
          const okCount = results.filter((r) => r && r.ok).length;
          const firstErr = (results.find((r) => r && !r.ok) || {}).error || "";
          sendResponse({
            ok: okCount > 0,
            count: okCount,
            name: (results.find((r) => r && r.ok) || {}).name || "",
            error: okCount > 0 ? "" : (firstErr || "Could not capture stream in page")
          });
        });
        return true;
      }
    });
  }
  if (typeof chrome !== "undefined" && chrome.storage && chrome.storage.onChanged && typeof chrome.storage.onChanged.addListener === "function") {
    chrome.storage.onChanged.addListener((changes, areaName) => {
      if (areaName === "local" && changes && changes.capturePaused) {
        capturePaused = changes.capturePaused.newValue === true;
      }
    });
  }

  function isCapturable(rawUrl) {
    const type = extensionOf(rawUrl);
    return !!type && captureTypes.has(type);
  }

  // ---- Google Drive virus-scan warning page -----------------------------
  // A large shared file shows an interstitial whose "Download anyway" button
  // submits a form. Chrome would start its own download from that submit; hand
  // the equivalent GET URL to Gannet instead. The form carries the file id,
  // export flag, confirm token, and sometimes uuid/at/authuser fields.
  function driveTarget(rawHref) {
    try {
      const target = new URL(rawHref || "", location.href);
      if (target.protocol !== "http:" && target.protocol !== "https:") return null;
      if (!DRIVE_HOSTS.has(target.hostname.toLowerCase())) return null;
      const path = target.pathname.toLowerCase();
      if (!path.endsWith("/uc") && !path.endsWith("/download")) return null;
      return target;
    } catch (_) {
      return null;
    }
  }

  function isDriveDownloadForm(form) {
    if (!form || form.tagName !== "FORM") return false;
    const target = driveTarget(form.getAttribute("action") || form.action || location.href);
    if (!target) return false;
    return !!target.searchParams.get("id")
      || !!form.querySelector('input[name="id"]');
  }

  function isDriveDownloadAnchor(anchor) {
    if (!anchor || !anchor.href) return false;
    const target = driveTarget(anchor.href);
    return !!target && !!target.searchParams.get("id");
  }

  function canonicalDriveUrl(form, rawHref) {
    let source;
    try {
      source = new URL(rawHref || (form && (form.getAttribute("action") || form.action)) || location.href, location.href);
    } catch (_) {
      return "";
    }
    if (!driveTarget(source.href)) return "";
    const params = new URLSearchParams(source.search);
    if (form) {
      for (const field of Array.from(form.elements)) {
        const name = field.name;
        if (!name || field.disabled) continue;
        const type = String(field.type || "").toLowerCase();
        if (type === "submit" || type === "button" || type === "reset"
            || type === "file" || type === "image") continue;
        if ((type === "checkbox" || type === "radio") && !field.checked) continue;
        params.set(name, field.value);
      }
    }
    if (!params.get("id")) {
      try {
        const pageId = new URL(location.href).searchParams.get("id");
        if (pageId) params.set("id", pageId);
      } catch (_) { /* ignore */ }
    }
    if (!params.get("id")) return "";
    if (!params.get("authuser")) {
      try {
        const authuser = new URL(location.href).searchParams.get("authuser");
        if (authuser) params.set("authuser", authuser);
      } catch (_) { /* ignore */ }
    }
    // confirm=t is the documented way to skip the warning; keep every other
    // form field (uuid/at/authuser) because Drive checks them together.
    params.set("export", "download");
    params.set("confirm", "t");
    return "https://drive.usercontent.google.com/download?" + params.toString();
  }

  function cleanDriveName(raw) {
    let name = String(raw || "").replace(/[\u0000-\u001f\u007f]/g, " ").trim();
    const slash = Math.max(name.lastIndexOf("/"), name.lastIndexOf("\\"));
    if (slash >= 0) name = name.slice(slash + 1);
    name = name.replace(/^["'\u201c\u201d]+|["'\u201c\u201d]+$/g, "").trim();
    if (!name || name.length > 255) return "";
    if (/^(download|uc|file|download\.bin)$/i.test(name)) return "";
    return name;
  }

  function driveFileName() {
    const link = document.querySelector(".uc-name-size a");
    if (link) {
      const name = cleanDriveName(link.textContent);
      if (name) return name;
    }
    const caption = document.querySelector(".uc-warning-subcaption");
    const text = caption ? String(caption.textContent || "").replace(/\s+/g, " ").trim() : "";
    const patterns = [
      /^(.*?)\s*\([^)]*\)\s*is too large for Google to scan/i,
      /^(.*?)\s*\([^)]*\)\s*is too large/i,
      /^(.*?)\s+is too large for Google to scan/i
    ];
    for (const pattern of patterns) {
      const match = text.match(pattern);
      if (match) {
        const name = cleanDriveName(match[1]);
        if (name) return name;
      }
    }
    return "";
  }

  function submitDriveForm(form, fallbackHref) {
    if (form) {
      try {
        HTMLFormElement.prototype.submit.call(form);
        return;
      } catch (_) {
        try { form.submit(); return; } catch (_) { /* fall through */ }
      }
    }
    if (fallbackHref) {
      try { window.location.assign(fallbackHref); } catch (_) { /* ignore */ }
    }
  }

  function driveFallback(form, href, url, reason) {
    const submit = () => submitDriveForm(form, href);
    try {
      console.info("[Gannet] drive takeover handoff failed, falling back",
        JSON.stringify({ decision: "fallback-pass", reason: reason || "native messaging unavailable", host: redactHost(url) }));
    } catch (_) { /* diagnostics must never break the fallback */ }
    try {
      chrome.runtime.sendMessage({ type: "gannet-fallback", url }, () => {
        void chrome.runtime.lastError;
        submit();
      });
    } catch (_) {
      submit();
    }
  }

  function startDriveTakeover(form, url, href) {
    const name = driveFileName();
    try {
      chrome.runtime.sendMessage({
        type: "gannet-takeover",
        url,
        referrer: location.href,
        name,
        forced: true
      }, (reply) => {
        if (chrome.runtime.lastError || !reply || !reply.ok) {
          const reason = chrome.runtime.lastError
            ? String(chrome.runtime.lastError.message || "native messaging unavailable").slice(0, 120)
            : (reply && reply.error) ? String(reply.error).slice(0, 120) : "empty host reply";
          driveFallback(form, href, url, reason);
        }
      });
    } catch (_) {
      driveFallback(form, href, url);
    }
  }

  function handleDriveControlClick(event) {
    if (!event.isTrusted || event.defaultPrevented || event.button !== 0) return false;
    if (capturePaused && keyDecision(event) !== "force") return false;
    let node = event.target;
    if (node && node.nodeType === Node.TEXT_NODE) node = node.parentElement;
    if (!node || !node.closest) return false;

    const form = node.closest("form");
    const driveForm = form && isDriveDownloadForm(form) ? form : null;
    const anchor = node.closest("a[href]");
    const driveAnchor = !driveForm && anchor && isDriveDownloadAnchor(anchor) ? anchor : null;
    if (!driveForm && !driveAnchor) return false;

    if (driveForm) {
      const control = node.closest("#uc-download-link, input[type=submit], button[type=submit], button:not([type])");
      if (!control || (control.form && control.form !== driveForm)) return false;
    }
    if (keyDecision(event) === "prevent") {
      // The configured prevent modifier lets the browser handle Drive too.
      driveBypassUntil = Date.now() + 1000;
      return false;
    }
    const url = driveForm ? canonicalDriveUrl(driveForm) : canonicalDriveUrl(null, driveAnchor.href);
    if (!url || excludedTarget(url)) return false;

    event.preventDefault();
    event.stopPropagation();
    event.stopImmediatePropagation();
    startDriveTakeover(driveForm, url, driveAnchor ? driveAnchor.href : "");
    return true;
  }

  function anchorFrom(event) {
    let node = event.target;
    if (node && node.nodeType === Node.TEXT_NODE) node = node.parentElement;
    return node && node.closest ? node.closest("a[href]") : null;
  }

  function shouldCapture(event, anchor) {
    if (!event.isTrusted || event.defaultPrevented || event.button !== 0) return false;
    const decision = keyDecision(event);
    if (decision === "prevent") return false;
    if (!/^https?:/i.test(anchor.href)) return false;
    if (decision === "force") return true; // force any http(s) link
    if (capturePaused) return false;
    if (excludedTarget(anchor.href)) return false;
    if (anchor.hasAttribute("download") || isCapturable(anchor.href)) return true;
    const extractedName = extractAnchorFileName(anchor, anchor.href);
    if (extractedName) {
      const ext = extensionOf("file." + extractedName) || extensionOf(extractedName);
      if (ext && captureTypes.has(ext)) return true;
    }
    return false;
  }

  function extractAnchorFileName(anchor, rawUrl) {
    if (!anchor) return "";
    try {
      const attr = (typeof anchor.getAttribute === "function" && anchor.getAttribute("download")) || "";
      if (attr && attr.trim()) return attr.trim();

      const dataName = (typeof anchor.getAttribute === "function" && (anchor.getAttribute("data-filename") || anchor.getAttribute("data-download"))) || "";
      if (dataName && dataName.trim()) return dataName.trim();

      const titleAttr = (typeof anchor.getAttribute === "function" && (anchor.getAttribute("title") || anchor.getAttribute("aria-label"))) || "";
      if (titleAttr && titleAttr.trim() && /\.[a-zA-Z0-9]{2,8}$/.test(titleAttr.trim()) && titleAttr.trim().length < 120) {
        return titleAttr.trim();
      }

      const rawText = anchor.innerText || anchor.textContent || "";
      if (rawText && typeof rawText === "string") {
        const text = rawText.trim()
          .replace(/^[\s\r\n\t]+|[\s\r\n\t]+$/g, "")
          .replace(/^download\s+/i, "")
          .replace(/\s*\([^)]*(?:bytes|kb|mb|gb|tb|b|bit)\)/i, "")
          .replace(/\s*\([^)]*\)$/i, "")
          .trim();
        const dot = text.lastIndexOf(".");
        if (dot > 0 && dot < text.length - 1 && text.length < 120) {
          const ext = text.slice(dot + 1).trim();
          if (/^[a-zA-Z0-9]{2,8}$/.test(ext)) {
            return text;
          }
        }
      }
    } catch (_) {}
    return "";
  }

  function fallback(anchor, url) {
    try {
      chrome.runtime.sendMessage({ type: "gannet-fallback", url }, () => {
        void chrome.runtime.lastError;
        navigate(anchor, url);
      });
    } catch (_) {
      navigate(anchor, url);
    }
  }

  function navigate(anchor, url) {
    const target = (anchor.getAttribute("target") || "").toLowerCase();
    if (target === "_blank") window.open(url, "_blank", "noopener");
    else window.location.assign(url);
  }

  function isWhatsApp() {
    try {
      const h = location.hostname || (location.href ? new URL(location.href).hostname : "") || "";
      return hostMatches(h, "whatsapp.com") || hostMatches(h, "whatsapp.net");
    } catch (_) {
      return false;
    }
  }

  // ---- MEGA public file & folder Download-button takeover ---------------
  let megaBypassUntil = 0;

  function isPublicMegaShareUrl(rawUrl) {
    try {
      const u = new URL(rawUrl);
      const h = u.hostname.toLowerCase();
      if (!(h === "mega.nz" || h === "www.mega.nz" || h === "mega.co.nz" || h === "www.mega.co.nz" || h === "mega.io" || h === "www.mega.io")) {
        return false;
      }
      const frag = (u.hash || "").replace(/^#/, "");
      if (!frag) return false;
      if (/^F?![A-Za-z0-9_-]{4,}![A-Za-z0-9_-]{10,}/i.test(frag)) return true;
      return /^\/(?:file|folder|embed)\/[A-Za-z0-9_-]{4,}/i.test(u.pathname);
    } catch (_) {
      return false;
    }
  }

  function buildMegaTargetUrl(pageHref, selectedNodes, isZip) {
    try {
      const u = new URL(pageHref);
      const frag = (u.hash || "").replace(/^#/, "");
      const pathMatch = /^\/folder\/([A-Za-z0-9_-]{4,16})/i.exec(u.pathname);
      if (!pathMatch) {
        return pageHref;
      }
      const folderId = pathMatch[1];
      const fragParts = frag.split("/").filter(Boolean);
      const folderKey = fragParts[0] || "";
      if (!folderKey) return pageHref;

      const selectedIds = selectedNodes.map((n) => n && n.id).filter((id) => /^[A-Za-z0-9_-]{4,16}$/.test(id));
      if (selectedNodes.length === 1 && selectedIds.length === 1) {
        const single = selectedNodes[0];
        const isSubFolder = single.classList && single.classList.contains("folder");
        if (!isSubFolder && !isZip) {
          return `${u.origin}/folder/${folderId}#${folderKey}/file/${selectedIds[0]}`;
        }
        if (isSubFolder) {
          const q = isZip ? "?mega_mode=zip" : "";
          return `${u.origin}/folder/${folderId}${q}#${folderKey}/folder/${selectedIds[0]}`;
        }
      }

      const qp = new URLSearchParams();
      if (isZip) qp.set("mega_mode", "zip");
      if (selectedIds.length > 0) qp.set("mega_sel", selectedIds.join(","));
      const qStr = qp.toString();
      const subSuffix = fragParts.length >= 3 && fragParts[1] === "folder" ? `/folder/${fragParts[2]}` : "";
      return `${u.origin}/folder/${folderId}${qStr ? "?" + qStr : ""}#${folderKey}${subSuffix}`;
    } catch (_) {
      return pageHref;
    }
  }

  function handleMegaControlClick(event) {
    if (Date.now() < megaBypassUntil) return false;
    if (!event.isTrusted || event.defaultPrevented || event.button !== 0) return false;
    if (!isPublicMegaShareUrl(location.href)) return false;
    if (keyDecision(event) === "prevent") return false;
    if (capturePaused && keyDecision(event) !== "force") return false;

    let node = event.target;
    if (node && node.nodeType === Node.TEXT_NODE) node = node.parentElement;
    if (!node || !node.closest) return false;

    const btn = node.closest("button, a.button, [role='button'], .context-button, .dropdown-item");
    if (!btn) return false;

    const text = String(btn.innerText || btn.textContent || "").replace(/\s+/g, " ").trim();
    const label = text || String(btn.getAttribute("aria-label") || btn.getAttribute("title") || btn.getAttribute("data-simpletip") || "").replace(/\s+/g, " ").trim();
    const isMenuOption = /^(?:Standard download|Download as a ZIP file)$/i.test(label);
    const isMainDownloadBtn = !isMenuOption
      && /^Download$/i.test(label)
      && (btn.matches(".fm-download, .download-file, button.context-button, .js-statusbarbtn.download, [class*='download']") || !!btn.closest(".fm-download-items, .context-menu, .download-actions, .mega-node"));

    if (!isMenuOption && !isMainDownloadBtn) return false;

    let selectedNodes = Array.from(document.querySelectorAll(".mega-node.ui-selected[id], .mega-node.selected[id]"));
    if (selectedNodes.length === 0) {
      const cardNode = node.closest(".mega-node[id]");
      if (cardNode && /^[A-Za-z0-9_-]{4,16}$/.test(cardNode.id)) {
        selectedNodes = [cardNode];
      }
    }
    const isFolderRoute = /^\/folder\//i.test(location.pathname) || /^#F!/i.test(location.hash || "");
    const inFilePreview = /\/file\/[A-Za-z0-9_-]{4,}/i.test(location.hash || "") || /^\/file\//i.test(location.pathname) || /^#![A-Za-z0-9_-]+![A-Za-z0-9_-]+/i.test(location.hash || "");

    // On a folder page with no selection, clicking the top "Download" button
    // opens Mega's dropdown ("Standard download" / "Download as a ZIP file").
    // Let the dropdown open, then intercept whichever option the user clicks.
    if (isFolderRoute && !inFilePreview && isMainDownloadBtn) {
      if (selectedNodes.length === 0) return false;
      if (selectedNodes.length === 1 && selectedNodes[0].classList && selectedNodes[0].classList.contains("folder") && btn.closest(".submenu-button, .context-menu")) {
        return false;
      }
    }

    const isZip = /zip/i.test(label);
    const targetUrl = (inFilePreview || !isFolderRoute)
      ? location.href
      : buildMegaTargetUrl(location.href, selectedNodes, isZip);

    event.preventDefault();
    event.stopPropagation();
    event.stopImmediatePropagation();

    try {
      chrome.runtime.sendMessage({
        type: "gannet-takeover",
        url: targetUrl,
        referrer: location.href,
        name: "",
        forced: true
      }, (reply) => {
        if (chrome.runtime.lastError || !reply || !reply.ok) {
          megaBypassUntil = Date.now() + 2000;
          try { btn.click(); } catch (_) {}
        }
      });
    } catch (_) {
      megaBypassUntil = Date.now() + 2000;
      try { btn.click(); } catch (_) {}
    }
    return true;
  }

  document.addEventListener("click", (event) => {
    if (isWhatsApp()) return;
    if (keyDecision(event) === "prevent") {
      const preventedAnchor = anchorFrom(event);
      if (preventedAnchor && /^https?:/i.test(preventedAnchor.href)) {
        const preventedName = extractAnchorFileName(preventedAnchor, preventedAnchor.href);
        const preventedExt = preventedName
          ? (extensionOf("file." + preventedName) || extensionOf(preventedName))
          : "";
        if (preventedAnchor.hasAttribute("download")
            || isCapturable(preventedAnchor.href)
            || (preventedExt && captureTypes.has(preventedExt))) {
          try {
            chrome.runtime.sendMessage({ type: "gannet-fallback", url: preventedAnchor.href }, () => {
              void chrome.runtime.lastError;
            });
          } catch (_) {}
        }
      }
      return;
    }
    if (handleDriveControlClick(event)) return;
    if (handleMegaControlClick(event)) return;
    const anchor = anchorFrom(event);
    if (!anchor || !shouldCapture(event, anchor)) return;
    const url = anchor.href;
    event.preventDefault();
    event.stopPropagation();

    const name = extractAnchorFileName(anchor, url);

    try {
      chrome.runtime.sendMessage({
        type: "gannet-takeover",
        url,
        referrer: location.href,
        name,
        forced: anchor.hasAttribute("download") || keyDecision(event) === "force"
      }, (reply) => {
        if (chrome.runtime.lastError || !reply || !reply.ok) {
          if (reply && reply.ignored) { navigate(anchor, url); return; }
          const reason = chrome.runtime.lastError
            ? String(chrome.runtime.lastError.message || "native messaging unavailable").slice(0, 120)
            : (reply && reply.error) ? String(reply.error).slice(0, 120) : "empty host reply";
          try {
            console.info("[Gannet] takeover handoff failed, falling back",
              JSON.stringify({ decision: "fallback-pass", reason, host: redactHost(anchor.href) }));
          } catch (_) { /* diagnostics never break the fallback */ }
          fallback(anchor, url);
        }
      });
    } catch (_) {
      fallback(anchor, url);
    }
  }, true);

  // Keyboard Enter (or a page script calling requestSubmit) skips the click
  // path above but still fires a submit event on the Drive warning form.
  document.addEventListener("submit", (event) => {
    if (isWhatsApp()) return;
    if (Date.now() < driveBypassUntil) return;
    if (capturePaused && keyDecision(event) !== "force") return;
    const form = event.target;
    if (!isDriveDownloadForm(form) || event.defaultPrevented) return;
    const url = canonicalDriveUrl(form);
    if (!url || excludedTarget(url)) return;
    event.preventDefault();
    event.stopPropagation();
    event.stopImmediatePropagation();
    startDriveTakeover(form, url, "");
  }, true);

  // Relay browser-internal stream captures (Telegram ServiceWorker / blob)
  // from webapp_download_main.js to the extension background worker.
  if (typeof window !== "undefined"
      && typeof window.addEventListener === "function"
      && typeof chrome !== "undefined"
      && chrome.runtime
      && typeof chrome.runtime.connect === "function") {
    let streamPort = null;
    const activeStreamIds = new Set();

    function uint8ToBase64(bytes) {
      if (!bytes || bytes.length === 0) return "";
      const parts = [];
      const stride = 0x4000;
      for (let i = 0; i < bytes.length; i += stride) {
        const sub = bytes.subarray(i, Math.min(i + stride, bytes.length));
        parts.push(String.fromCharCode.apply(null, sub));
      }
      return btoa(parts.join(""));
    }

    function ensureStreamPort() {
      if (streamPort) return streamPort;
      streamPort = chrome.runtime.connect({ name: "gannet-stream-port" });
      streamPort.onMessage.addListener((reply) => {
        if (!reply || !reply.id) return;
        if (reply.action === "opened") {
          if (!reply.ok) activeStreamIds.delete(reply.id);
          window.postMessage({ __gannetStreamCtrl: "opened", id: reply.id, ok: !!reply.ok }, "*");
        } else if (reply.action === "ack") {
          if (!reply.ok) activeStreamIds.delete(reply.id);
          window.postMessage({ __gannetStreamCtrl: "ack", id: reply.id, ok: !!reply.ok }, "*");
        }
      });
      streamPort.onDisconnect.addListener(() => {
        void chrome.runtime.lastError;
        streamPort = null;
        for (const id of activeStreamIds) {
          window.postMessage({ __gannetStreamCtrl: "opened", id, ok: false }, "*");
          window.postMessage({ __gannetStreamCtrl: "ack", id, ok: false }, "*");
        }
        activeStreamIds.clear();
      });
      return streamPort;
    }

    window.addEventListener("message", (event) => {
      if (event.source !== window || !event.data || !event.data.__gannetStream) return;
      const msg = event.data;
      if (typeof msg.id !== "string" || !msg.id) return;
      try {
        const port = ensureStreamPort();
        if (msg.__gannetStream === "open") {
          activeStreamIds.add(msg.id);
          port.postMessage({
            action: "open",
            id: msg.id,
            url: typeof msg.url === "string" ? msg.url : "",
            name: typeof msg.name === "string" ? msg.name : "",
            fileSize: typeof msg.fileSize === "number" ? msg.fileSize : 0,
            mime: typeof msg.mime === "string" ? msg.mime : "",
            referrer: typeof msg.referrer === "string" ? msg.referrer : location.href
          });
        } else if (msg.__gannetStream === "chunk") {
          if (!activeStreamIds.has(msg.id)) return;
          let b64 = typeof msg.b64 === "string" ? msg.b64 : "";
          if (!b64 && msg.buf && typeof msg.buf.byteLength === "number" && msg.buf.byteLength > 0) {
            b64 = uint8ToBase64(new Uint8Array(msg.buf));
          }
          if (!b64) {
            activeStreamIds.delete(msg.id);
            window.postMessage({ __gannetStreamCtrl: "ack", id: msg.id, ok: false }, "*");
            port.postMessage({ action: "finish", id: msg.id, error: "Empty chunk payload" });
            return;
          }
          port.postMessage({ action: "chunk", id: msg.id, b64 });
        } else if (msg.__gannetStream === "finish") {
          activeStreamIds.delete(msg.id);
          port.postMessage({
            action: "finish",
            id: msg.id,
            error: typeof msg.error === "string" ? msg.error : null
          });
        }
      } catch (_) {
        activeStreamIds.delete(msg.id);
        window.postMessage({ __gannetStreamCtrl: "opened", id: msg.id, ok: false }, "*");
        window.postMessage({ __gannetStreamCtrl: "ack", id: msg.id, ok: false }, "*");
      }
    });
  }
})();
