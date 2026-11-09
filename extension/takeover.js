// Automatic link-download handoff. Runs at document_start in every frame so a
// trusted left-click on a downloadable link is offered to ReaDM before the
// browser starts its own download. Options -> General -> Keys chooses the
// modifiers that force a capture (default Ctrl / Cmd) or pass the click to the
// browser (default Alt). The Options -> File types policy is fetched from the
// background worker so excluded types/sites are left alone.
// If the native host is unavailable the click falls back to normal navigation
// instead of losing the download.
(() => {
  if (window.__readmTakeoverInstalled) return;
  window.__readmTakeoverInstalled = true;

  const DEFAULT_TYPES = new Set([
    "mp4", "webm", "mkv", "mov", "m4v", "avi", "flv", "wmv", "ts", "ogv",
    "mp3", "m4a", "aac", "opus", "ogg", "oga", "wav", "flac", "wma",
    "srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc",
    "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "mobi", "azw3",
    "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "iso",
    "exe", "msi", "msix", "appx", "apk", "dmg", "pkg", "deb", "rpm", "torrent"
  ]);
  let captureTypes = DEFAULT_TYPES;
  let excludedSites = [];
  let excludedAddresses = [];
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
    chrome.runtime.sendMessage({ type: "readm-config-request" }, (reply) => {
      void chrome.runtime.lastError;
      applyConfig(reply);
    });
  } catch (_) {
    // Background unavailable; defaults keep ordinary link takeover working.
  }

  function isCapturable(rawUrl) {
    const type = extensionOf(rawUrl);
    return !!type && captureTypes.has(type);
  }

  // ---- Google Drive virus-scan warning page -----------------------------
  // A large shared file shows an interstitial whose "Download anyway" button
  // submits a form. Chrome would start its own download from that submit; hand
  // the equivalent GET URL to ReaDM instead. The form carries the file id,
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
      console.info("[ReaDM] drive takeover handoff failed, falling back",
        JSON.stringify({ decision: "fallback-pass", reason: reason || "native messaging unavailable", host: redactHost(url) }));
    } catch (_) { /* diagnostics must never break the fallback */ }
    try {
      chrome.runtime.sendMessage({ type: "readm-fallback", url }, () => {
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
        type: "readm-takeover",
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
    if (excludedTarget(anchor.href)) return false;
    return anchor.hasAttribute("download") || isCapturable(anchor.href);
  }

  function fallback(anchor, url) {
    try {
      chrome.runtime.sendMessage({ type: "readm-fallback", url }, () => {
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

  document.addEventListener("click", (event) => {
    if (keyDecision(event) === "prevent") return;
    if (handleDriveControlClick(event)) return;
    const anchor = anchorFrom(event);
    if (!anchor || !shouldCapture(event, anchor)) return;
    const url = anchor.href;
    event.preventDefault();
    event.stopPropagation();

    try {
      chrome.runtime.sendMessage({
        type: "readm-takeover",
        url,
        referrer: location.href,
        name: anchor.getAttribute("download") || "",
        forced: anchor.hasAttribute("download") || keyDecision(event) === "force"
      }, (reply) => {
        if (chrome.runtime.lastError || !reply || !reply.ok) {
          if (reply && reply.ignored) { navigate(anchor, url); return; }
          const reason = chrome.runtime.lastError
            ? String(chrome.runtime.lastError.message || "native messaging unavailable").slice(0, 120)
            : (reply && reply.error) ? String(reply.error).slice(0, 120) : "empty host reply";
          try {
            console.info("[ReaDM] takeover handoff failed, falling back",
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
    if (Date.now() < driveBypassUntil) return;
    const form = event.target;
    if (!isDriveDownloadForm(form) || event.defaultPrevented) return;
    const url = canonicalDriveUrl(form);
    if (!url || excludedTarget(url)) return;
    event.preventDefault();
    event.stopPropagation();
    event.stopImmediatePropagation();
    startDriveTakeover(form, url, "");
  }, true);
})();
