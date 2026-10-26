// Automatic link-download handoff. Runs at document_start in every frame so a
// trusted left-click on a downloadable link is offered to ReaDM before the
// browser starts its own download. Ctrl (or Cmd) forces capture of any http(s)
// link, Alt lets the browser handle it. The Options -> File types policy is
// fetched from the background worker so excluded types/sites are left alone.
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

  function anchorFrom(event) {
    let node = event.target;
    if (node && node.nodeType === Node.TEXT_NODE) node = node.parentElement;
    return node && node.closest ? node.closest("a[href]") : null;
  }

  function shouldCapture(event, anchor) {
    if (!event.isTrusted || event.defaultPrevented || event.button !== 0) return false;
    if (event.altKey || event.shiftKey) return false; // Alt = browser, Shift = new window
    if (!/^https?:/i.test(anchor.href)) return false;
    if (event.ctrlKey || event.metaKey) return true; // force any http(s) link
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
    if (event.ctrlKey && event.altKey) return;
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
        forced: anchor.hasAttribute("download") || event.ctrlKey || event.metaKey
      }, (reply) => {
        if (chrome.runtime.lastError || !reply || !reply.ok) {
          if (reply && reply.ignored) navigate(anchor, url);
          else fallback(anchor, url);
        }
      });
    } catch (_) {
      fallback(anchor, url);
    }
  }, true);
})();
