// Gannet connector (MV3 service worker) - adds a context-menu entry on links,
// a toolbar action for the current page, and the media-panel bridge. All
// captures travel to the Gannet native messaging host, which hands them to the
// running Gannet shell over its SID-scoped Gannet.Capture pipe.
//
// Stream detection: the panel cannot see MSE traffic from page JS, so the
// worker observes HLS/DASH manifests per tab (URL shape) and by response
// content-type (extensionless manifests). Requests issued from a service
// worker carry tabId -1, so those are bucketed by initiator origin instead.
// Main-frame navigation resets the tab's list and its origin bucket.
const streamsByTab = new Map();
const streamsByOrigin = new Map();
const STREAM_CAP = 32;
const ORIGIN_STREAM_TTL_MS = 10 * 60 * 1000;

// Session storage recovery so Service Worker terminations in MV3 don't lose stream items
if (typeof chrome !== "undefined" && chrome.storage && chrome.storage.session) {
  chrome.storage.session.get(["streamsByTab", "streamsByOrigin"]).then((data) => {
    if (data && data.streamsByTab) {
      for (const [k, v] of Object.entries(data.streamsByTab)) streamsByTab.set(Number(k), v);
    }
    if (data && data.streamsByOrigin) {
      for (const [k, v] of Object.entries(data.streamsByOrigin)) streamsByOrigin.set(k, v);
    }
  }).catch(() => {});
}

function persistStreams() {
  if (typeof chrome !== "undefined" && chrome.storage && chrome.storage.session) {
    const tabObj = {};
    for (const [k, v] of streamsByTab.entries()) tabObj[k] = v;
    const origObj = {};
    for (const [k, v] of streamsByOrigin.entries()) origObj[k] = v;
    chrome.storage.session.set({ streamsByTab: tabObj, streamsByOrigin: origObj }).catch(() => {});
  }
}

function friendlyHostError(err) {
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

const VIDEO_EXT = /\.(mp4|webm|mkv|mov|m4v|avi|flv|wmv|ts|ogv)(?:$|[?#/&=])/i;
const AUDIO_EXT = /\.(mp3|m4a|aac|opus|ogg|oga|wav|flac|wma)(?:$|[?#/&=])/i;
const SUB_EXT = /\.(srt|vtt|sub|ass|ttml|dfxp|lrc)(?:$|[?#/&=])/i;
const DOC_EXT = /\.(pdf|doc|docx|xls|xlsx|ppt|pptx|txt|epub)(?:$|[?#/&=])/i;
const ARCHIVE_EXT = /\.(zip|rar|7z|tar|gz|bz2|xz|iso)(?:$|[?#/&=])/i;
const PROGRAM_EXT = /\.(exe|msi|msix|appx|apk|dmg|pkg|deb|rpm)(?:$|[?#/&=])/i;

// Automatic takeover types. The user can edit this list in Options -> File
// types; the shell writes the policy to settings.json and the native host
// serves it through the gannet-config message.
const DEFAULT_CAPTURE_TYPES = [
  "mp4", "webm", "mkv", "mov", "m4v", "avi", "flv", "wmv", "ts", "ogv",
  "mp3", "m4a", "aac", "opus", "ogg", "oga", "wav", "flac", "wma",
  "srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc",
  "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "mobi", "azw3", "csv",
  "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "iso", "cab", "z",
  "exe", "msi", "msix", "appx", "apk", "xapk", "apkm", "dmg", "pkg", "deb", "rpm", "torrent",
  "jar", "bin", "img",
  "jpg", "jpeg", "png", "gif", "webp", "svg", "bmp", "ico", "tif", "tiff", "avif", "heic", "heif",
  "woff", "woff2", "ttf", "otf", "eot"
];
const CAPTURE_MIME_MAP = {
  "application/zip": "zip",
  "application/x-zip": "zip",
  "application/x-zip-compressed": "zip",
  "application/x-rar": "rar",
  "application/x-rar-compressed": "rar",
  "application/vnd.rar": "rar",
  "application/x-7z-compressed": "7z",
  "application/x-tar": "tar",
  "application/gzip": "gz",
  "application/x-gzip": "gz",
  "application/x-bzip2": "bz2",
  "application/x-xz": "xz",
  "application/x-iso9660-image": "iso",
  "application/pdf": "pdf",
  "application/msword": "doc",
  "application/vnd.openxmlformats-officedocument.wordprocessingml.document": "docx",
  "application/vnd.ms-excel": "xls",
  "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet": "xlsx",
  "application/vnd.ms-powerpoint": "ppt",
  "application/vnd.openxmlformats-officedocument.presentationml.presentation": "pptx",
  "application/epub+zip": "epub",
  "application/x-mobipocket-ebook": "mobi",
  "application/vnd.amazon.ebook": "azw3",
  "application/x-msdownload": "exe",
  "application/x-msdos-program": "exe",
  "application/x-msi": "msi",
  "application/vnd.android.package-archive": "apk",
  "application/x-apple-diskimage": "dmg",
  "application/x-bittorrent": "torrent",
  "text/plain": "txt",
  "text/vtt": "vtt",
  "application/x-subrip": "srt",
  "video/mp4": "mp4",
  "video/webm": "webm",
  "video/x-matroska": "mkv",
  "video/quicktime": "mov",
  "video/x-m4v": "m4v",
  "video/x-msvideo": "avi",
  "video/x-flv": "flv",
  "video/x-ms-wmv": "wmv",
  "video/mp2t": "ts",
  "video/ogg": "ogv",
  "audio/mpeg": "mp3",
  "audio/mp4": "m4a",
  "audio/aac": "aac",
  "audio/opus": "opus",
  "audio/ogg": "ogg",
  "audio/wav": "wav",
  "audio/x-wav": "wav",
  "audio/flac": "flac",
  "audio/x-ms-wma": "wma",
  "image/jpeg": "jpg",
  "image/png": "png",
  "image/webp": "webp",
  "image/gif": "gif",
  "image/svg+xml": "svg",
  "image/bmp": "bmp",
  "image/x-icon": "ico",
  "image/vnd.microsoft.icon": "ico",
  "image/tiff": "tif",
  "image/avif": "avif",
  "image/heic": "heic",
  "image/heif": "heif",
  "font/woff": "woff",
  "font/woff2": "woff2",
  "font/ttf": "ttf",
  "font/otf": "otf",
  "application/font-woff": "woff",
  "application/x-font-woff": "woff",
  "application/x-font-ttf": "ttf",
  "application/x-font-truetype": "ttf",
  "application/x-font-opentype": "otf",
  "application/vnd.ms-fontobject": "eot",
  "application/font-sfnt": "ttf",
  "text/csv": "csv",
  "application/csv": "csv",
  "application/java-archive": "jar",
  "application/vnd.ms-cab-compressed": "cab"
};
const CAPTURE_RULES_KEY = "captureRules";
const CAPTURE_RULES_TTL_MS = 60000;
const CAPTURE_RULES_RETRY_MS = 15000;
// Media panel policy travels with the capture rules: the shell writes it to
// settings.json, so it shares the same fetch, clamp, cache, and TTL.
const DEFAULT_MEDIA_MIN_SIZE_MB = 1;
const MAX_MEDIA_MIN_SIZE_MB = 10240;
const DEFAULT_FORCE_KEY = "ctrl";
const DEFAULT_PREVENT_KEY = "alt";

function normalizeSpecialKey(raw) {
  const value = String(raw == null ? "" : raw).trim().toLowerCase();
  switch (value) {
    case "":
    case "none":
    case "off":
    case "disabled":
      return "none";
    case "ctrl":
    case "control":
    case "ctl":
    case "cmd":
    case "command":
    case "meta":
    case "win":
      return "ctrl";
    case "shift":
      return "shift";
    case "alt":
    case "option":
    case "opt":
      return "alt";
    default:
      return "none";
  }
}

function resolveSpecialKeys(forceRaw, preventRaw) {
  const force = normalizeSpecialKey(forceRaw);
  let prevent = normalizeSpecialKey(preventRaw);
  if (force === prevent && force !== "none") prevent = "none";
  return { forceKey: force, preventKey: prevent };
}
let captureRules = null;
let captureRulesLoad = null;
let captureRulesFetch = null;
let captureRulesRetryAt = 0;
const CAPTURE_PAUSED_KEY = "capturePaused";
let capturePausedState = null;
let capturePausedLoad = null;
const SESSION_BROWSER_SITES_KEY = "siteBrowserUntilRestart";
const SESSION_BROWSER_SITES_CAP = 256;
let sessionBrowserSitesMap = null;
let sessionBrowserSitesFallback = {};
let sessionBrowserSitesLoad = null;
const BROWSER_KEPT_KEY = "browserKeptDownloads";
const BROWSER_KEPT_CAP = 50;
const BROWSER_KEPT_REASONS = new Set(["site-rule", "paused", "force-browser", "offline"]);
let browserKeptWriteChain = Promise.resolve();
const SITE_RULE_DECISIONS = new Set(["use-gannet", "browser-until-restart", "always-browser"]);
const SITE_RULE_TIMEOUT_MS = 2500;
const POPUP_POLL_INTERVAL_MS = 1000;
const POPUP_POLL_TIMEOUT_MS = 900;
const POPUP_STATUS_CACHE_MS = 2000;
const popupPorts = new Set();
let popupNativePort = null;
let popupPollTimer = null;
let popupPollTimeout = null;
let popupPollSeq = 0;
let popupPollPendingReqId = null;
let lastPopupStatus = null;
let lastPopupStatusAt = 0;
const FALLBACK_TTL_MS = 15000;
const fallbackUntil = new Map();
const fallbackTabs = new Map();
const downloadTakeovers = new Set();
const cookieCache = new Map();
const COOKIE_CACHE_MS = 30000;

// Attachment-disposition tracking: a response declaring `Content-Disposition:
// attachment` is a file download by definition, even without a file extension.
// ABDM/IDM capture these unconditionally; gating by File-types policy meant an
// extensionless authenticated download never reached the desktop app. URLs
// noted here are handed to Gannet as capturable downloads regardless of file
// type. Query strings are never kept in the cache key beyond what we already
// have in memory (we store the full url for lookup) - diagnostics redact it.
const attachmentUrlCache = new Map();
const ATTACHMENT_CACHE_CAP = 256;
const ATTACHMENT_CACHE_TTL_MS = 2 * 60 * 1000;
// Host extraction for full URLs, blob:/filesystem: URLs (whose origin is
// embedded in the path) and bare origins. Boundary matching is delegated to
// siteMatches() ("example.com" or any subdomain, never "badexample.com" or
// "example.com.evil.com"); substring checks on the raw URL string accept
// both attack shapes (CodeQL js/incomplete-url-substring-sanitization).
function hostnameOfUrl(raw) {
  const value = String(raw || "").trim();
  if (!value) return "";
  try {
    const u = new URL(value);
    if (u.protocol === "blob:" || u.protocol === "filesystem:") {
      try { return new URL(u.pathname).hostname.toLowerCase(); } catch (_) { return ""; }
    }
    return (u.hostname || "").toLowerCase();
  } catch (_) { return ""; }
}

function urlHostMatches(raw, domain) {
  return siteMatches(domain, hostnameOfUrl(raw));
}

function isWhatsAppTraffic(url, initiator) {
  if (urlHostMatches(url, "whatsapp.net") || urlHostMatches(url, "whatsapp.com")) return true;
  if (urlHostMatches(initiator, "whatsapp.net") || urlHostMatches(initiator, "whatsapp.com")) return true;
  if (/\.enc(?:$|[?#/&=])/i.test(String(url || ""))) return true;
  return false;
}

function noteAttachment(url, initiator) {
  if (typeof url !== "string" || !/^https?:/i.test(url)) return;
  if (isWhatsAppTraffic(url, initiator)) return;
  const now = Date.now();
  attachmentUrlCache.set(url, now);
  try { console.info("[Gannet] attachment noted", redactUrlForLog(url)); } catch (_) {}
  if (attachmentUrlCache.size > ATTACHMENT_CACHE_CAP) {
    for (const [key, at] of attachmentUrlCache) {
      if (now - at > ATTACHMENT_CACHE_TTL_MS) attachmentUrlCache.delete(key);
    }
    while (attachmentUrlCache.size > ATTACHMENT_CACHE_CAP) {
      attachmentUrlCache.delete(attachmentUrlCache.keys().next().value);
    }
  }
}
function attachmentNoted(url) {
  if (typeof url !== "string" || !url) return false;
  const at = attachmentUrlCache.get(url);
  if (!at) return false;
  if (Date.now() - at > ATTACHMENT_CACHE_TTL_MS) {
    attachmentUrlCache.delete(url);
    return false;
  }
  return true;
}
// Origin + path only: query strings (signed tokens, auth material) are never
// written to the log.
function redactUrlForLog(raw) {
  try {
    const u = new URL(raw);
    return u.origin + u.pathname;
  } catch (_) {
    return "invalid-url";
  }
}

// Media panel size measurement: the host probes real segment sizes so the menu
// stops promising peak-bitrate totals. Successes are cached per variant; the
// panel itself rate-limits retries, so failures are not cached here.
const measureCache = new Map();
const measureInflight = new Map();
const MEASURE_CACHE_MS = 10 * 60 * 1000;
const MEASURE_CACHE_CAP = 64;

// Chromium replays historical DownloadItems through downloads.onCreated when
// the service worker starts (browser restart, extension reload). IDs are
// stable for the lifetime of a profile, so a persisted set is the reliable
// once-only guard; the in_progress/startTime check below only narrows it.
const HANDLED_DOWNLOAD_KEY = "handledDownloadIds";
const HANDLED_DOWNLOAD_SESSION_KEY = "handledDownloadSessionStart";
const HANDLED_DOWNLOAD_CAP = 800;
let handledDownloadIds = null;
let handledDownloadLoad = null;

function loadHandledDownloadIds() {
  if (handledDownloadIds) return Promise.resolve(handledDownloadIds);
  if (!handledDownloadLoad) {
    handledDownloadLoad = chrome.storage.local.get(HANDLED_DOWNLOAD_KEY)
      .then((data) => {
        const raw = data && Array.isArray(data[HANDLED_DOWNLOAD_KEY]) ? data[HANDLED_DOWNLOAD_KEY] : [];
        handledDownloadIds = new Set(raw.filter((id) => Number.isInteger(id)));
        return handledDownloadIds;
      })
      .catch(() => {
        handledDownloadIds = new Set();
        return handledDownloadIds;
      });
  }
  return handledDownloadLoad;
}

function markHandledNow(id) {
  if (!handledDownloadIds) return true;
  if (handledDownloadIds.has(id)) return false;
  handledDownloadIds.add(id);
  while (handledDownloadIds.size > HANDLED_DOWNLOAD_CAP) handledDownloadIds.delete(handledDownloadIds.values().next().value);
  try { void chrome.storage.local.set({ [HANDLED_DOWNLOAD_KEY]: Array.from(handledDownloadIds) }).catch(() => {}); } catch (_) {}
  return true;
}

async function rememberDownloadId(id) {
  const ids = await loadHandledDownloadIds();
  if (ids.has(id)) return false;
  ids.add(id);
  while (ids.size > HANDLED_DOWNLOAD_CAP) {
    const oldest = ids.values().next().value;
    ids.delete(oldest);
  }
  try {
    await chrome.storage.local.set({ [HANDLED_DOWNLOAD_KEY]: Array.from(ids) });
  } catch (_) {
    // Storage being unavailable must not block a legitimate capture; the
    // in-memory set still prevents duplicate work for this worker lifetime.
  }
  return true;
}

// On the first worker start of a browser session, mark every download the
// browser already knows about. Without this seed, the first restart after an
// upgrade has an empty persistent set and must rely only on the state/startTime
// heuristic. Session storage is cleared on browser shutdown but survives MV3
// worker restarts, so it distinguishes "new browser session" from "woken
// worker" without delaying normal captures.
async function seedHandledDownloadIds() {
  if (!chrome.storage || !chrome.storage.session) return;
  let session;
  try {
    session = await chrome.storage.session.get(HANDLED_DOWNLOAD_SESSION_KEY);
  } catch (_) {
    return;
  }
  if (session && session[HANDLED_DOWNLOAD_SESSION_KEY]) return;
  if (!chrome.downloads || typeof chrome.downloads.search !== "function") return;
  const ids = await loadHandledDownloadIds();
  let items;
  try {
    items = await chrome.downloads.search({});
  } catch (_) {
    return;
  }
  if (!Array.isArray(items)) return;
  items
    .filter((item) => item && Number.isInteger(item.id))
    .sort((a, b) => a.id - b.id)
    .forEach((item) => {
      ids.add(item.id);
      while (ids.size > HANDLED_DOWNLOAD_CAP) {
        const oldest = ids.values().next().value;
        ids.delete(oldest);
      }
    });
  try {
    await chrome.storage.local.set({ [HANDLED_DOWNLOAD_KEY]: Array.from(ids) });
    await chrome.storage.session.set({ [HANDLED_DOWNLOAD_SESSION_KEY]: Date.now() });
  } catch (_) {
    // Retry on the next worker start; capturing is never blocked by this.
  }
}

const handledDownloadSeed = seedHandledDownloadIds().catch(() => {});
handledDownloadSeed.then(() => { void ensureCaptureRules(); void isCapturePaused(); }).catch(() => {});

function sanitizeFileName(name, defaultExt) {
  if (!name) return defaultExt ? `download.${defaultExt}` : "download";
  const entityMap = { "&amp;": "&", "&quot;": "'", "&#39;": "'", "&apos;": "'", "&lt;": "(", "&gt;": ")", "&nbsp;": " " };
  // Single pass so "&amp;lt;" becomes "&lt;" (then filename-sanitized) instead
  // of being unescaped twice to "(" (CodeQL js/double-escaping).
  let clean = String(name)
    .replace(/&amp;|&quot;|&#39;|&apos;|&lt;|&gt;|&nbsp;/gi, (m) => {
      const key = m.toLowerCase();
      return Object.prototype.hasOwnProperty.call(entityMap, key) ? entityMap[key] : m;
    })
    .replace(/[\\/:*?"<>|]+/g, "-")
    .replace(/[\x00-\x1f\x7f]/g, "")
    .replace(/\s+/g, " ")
    .replace(/^[\s.\-_]+|[\s.\-_]+$/g, "")
    .trim();

  if (clean.length > 150) {
    const dot = clean.lastIndexOf(".");
    if (dot > 0 && dot >= clean.length - 8) {
      const ext = clean.slice(dot);
      const base = clean.slice(0, 150 - ext.length).trim();
      clean = base + ext;
    } else {
      clean = clean.slice(0, 150).trim();
    }
  }

  const rootName = clean.split(".")[0].toUpperCase();
  if (/^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$/.test(rootName)) {
    clean = "file_" + clean;
  }

  if (defaultExt) {
    const ext = defaultExt.replace(/^\./, "").toLowerCase();
    if (!clean.toLowerCase().endsWith("." + ext)) {
      clean = `${clean}.${ext}`;
    }
  }

  return clean || "download";
}

function parseTelegramStreamInfo(rawUrl) {
  try {
    const u = new URL(rawUrl);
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

function isTelegramSwUrl(rawUrl) {
  try {
    if (!rawUrl || !/^https?:/i.test(rawUrl)) return false;
    const u = new URL(rawUrl);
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

function downloadName(rawUrl, hintText) {
  try {
    // 1. If explicit hintText is passed (e.g. from context menu linkText or anchor text)
    if (typeof hintText === "string" && hintText.trim()) {
      let candidate = hintText.trim()
        .replace(/^[\s\r\n\t]+|[\s\r\n\t]+$/g, "")
        .replace(/^download\s+/i, "")
        .replace(/\s*\([^)]*(?:bytes|kb|mb|gb|tb|b|bit)\)/i, "")
        .replace(/\s*\([^)]*\)$/i, "")
        .trim();
      const dot = candidate.lastIndexOf(".");
      if (dot > 0 && dot < candidate.length - 1) {
        const ext = candidate.slice(dot + 1).trim();
        if (/^[a-zA-Z0-9]{2,8}$/.test(ext)) {
          return sanitizeFileName(candidate);
        }
      }
    }

    const tgInfo = parseTelegramStreamInfo(rawUrl);
    if (tgInfo) {
      if (tgInfo.fileName) return sanitizeFileName(tgInfo.fileName);
      const ext = mimeExtension(tgInfo.mimeType) || "mp4";
      return `Telegram_media.${ext}`;
    }

    const parsed = new URL(rawUrl);

    // 2. Query parameters inspection (Content-Disposition, filename, file, name, fn, f, doc, title)
    const params = parsed.searchParams;
    const rcd = params.get("response-content-disposition") || params.get("content-disposition");
    if (rcd) {
      const matchStar = rcd.match(/filename\*\s*=\s*(?:UTF-8''|utf-8'')?([^;]+)/i);
      if (matchStar && matchStar[1]) {
        try {
          const decoded = decodeURIComponent(matchStar[1].replace(/^["']|["']$/g, "").trim());
          if (decoded) return sanitizeFileName(decoded);
        } catch (_) {}
      }
      const matchPlain = rcd.match(/filename\s*=\s*"?([^";]+)"?/i);
      if (matchPlain && matchPlain[1]) {
        try {
          const decoded = decodeURIComponent(matchPlain[1].trim());
          if (decoded) return sanitizeFileName(decoded);
        } catch (_) {}
      }
    }

    const queryKeys = ["filename", "file_name", "file", "name", "fn", "f", "doc", "title"];
    for (const key of queryKeys) {
      const val = params.get(key);
      if (val && val.length > 2) {
        try {
          const decoded = decodeURIComponent(val.trim());
          const clean = decoded.split(/[\\/]/).pop() || "";
          if (clean && /\.[a-zA-Z0-9]{2,8}$/.test(clean)) {
            return sanitizeFileName(clean);
          }
        } catch (_) {}
      }
    }

    // 3. Pathname segments inspection
    const segments = parsed.pathname.split("/").filter(Boolean);
    if (segments.length > 0) {
      for (let i = segments.length - 1; i >= 0; i--) {
        let seg = segments[i];
        try { seg = decodeURIComponent(seg); } catch (_) {}
        seg = seg.trim();
        if (/\.[a-zA-Z0-9]{2,8}$/i.test(seg) && !/^(php|asp|aspx|jsp|cgi|htm|html|do|action)$/i.test(seg.split(".").pop())) {
          return sanitizeFileName(seg);
        }
      }

      // If no segment has an extension, take the last non-generic segment
      const genericNames = new Set(["download", "file", "get", "export", "media", "uc", "stream", "attachment", "raw", "latest", "view", "index"]);
      for (let i = segments.length - 1; i >= 0; i--) {
        let seg = segments[i];
        try { seg = decodeURIComponent(seg); } catch (_) {}
        seg = seg.trim();
        if (!genericNames.has(seg.toLowerCase()) && seg.length > 0) {
          return sanitizeFileName(seg);
        }
      }
    }

    return "download";
  } catch (_) {
    return "download";
  }
}

function downloadKind(rawUrl, mime) {
  const probe = String(rawUrl || "").toLowerCase();
  const type = String(mime || "").toLowerCase();
  if (type.startsWith("video/") || VIDEO_EXT.test(probe)) return "video";
  if (type.startsWith("audio/") || AUDIO_EXT.test(probe)) return "music";
  if (type.includes("vtt") || type.includes("ttml") || type.includes("subrip") || SUB_EXT.test(probe)) return "sub";
  if (type.includes("pdf") || DOC_EXT.test(probe)) return "doc";
  if (type.includes("zip") || type.includes("compressed") || ARCHIVE_EXT.test(probe)) return "archive";
  return "file";
}

// A capture's real name usually carries the extension even when the URL does
// not (Drive's /download, signed CDN paths). Prefer the name, then the URL.
function captureKind(name, url, mime) {
  const fromName = downloadKind(name, mime);
  return fromName === "file" ? downloadKind(url, mime) : fromName;
}

function isOpaqueMime(mime) {
  const type = String(mime || "").split(";")[0].trim().toLowerCase();
  return !type
    || type === "application/octet-stream"
    || type === "binary/octet-stream"
    || type === "application/unknown";
}

// Chrome reports the DownloadItem before it has parsed the response headers,
// so filename and mime can both be empty for an extensionless attachment.
function isOpaqueDownload(item) {
  if (!isOpaqueMime(item && item.mime)) return false;
  const name = item && item.filename ? item.filename.split(/[\\/]/).pop() : "";
  return !extensionFromName(name) && !extensionFromName((item && (item.finalUrl || item.url)) || "");
}

// Wait briefly for Chrome to fill in filename/mime from Content-Disposition.
// Twenty 250ms polls cover slow header-parsing/redirect/generation cases
// without stalling a large download (the browser copy continues during the wait).
async function settleOpaqueDownload(item) {
  let current = item;
  for (let attempt = 0; attempt < 20; attempt++) {
    await new Promise((resolve) => setTimeout(resolve, 250));
    try {
      const found = await chrome.downloads.search({ id: item.id });
      const next = Array.isArray(found) ? found[0] : null;
      if (!next || next.id !== item.id) break;
      current = next;
      const name = next.filename ? next.filename.split(/[\\/]/).pop() : "";
      if (name && extensionFromName(name)) break;
      if (!isOpaqueMime(next.mime)) break;
    } catch (_) {
      break;
    }
  }
  return current;
}

// Drive's download endpoints are files even when the response is a generic
// octet-stream with no filename. This is the fallback for a warning-form click
// that the content script could not intercept (for example a page-script
// submit); the extension still respects the user's excluded sites/addresses.
function isDriveDownloadUrl(rawUrl) {
  try {
    const target = new URL(rawUrl);
    if (target.protocol !== "http:" && target.protocol !== "https:") return false;
    const host = target.hostname.toLowerCase();
    if (host !== "drive.google.com" && host !== "docs.google.com"
        && host !== "drive.usercontent.google.com") return false;
    const path = target.pathname.toLowerCase();
    if (!path.endsWith("/uc") && !path.endsWith("/download")) return false;
    return target.searchParams.has("id");
  } catch (_) {
    return false;
  }
}

function normalizeCaptureType(raw) {
  const value = String(raw || "").trim().replace(/^[*\.]+/, "").toLowerCase();
  return /^[a-z0-9][a-z0-9+_-]{0,15}$/.test(value) ? value : "";
}

function normalizeRuleText(raw) {
  const value = String(raw || "").trim().toLowerCase();
  return value.length <= 512 ? value : "";
}

function normalizeMediaMinSizeMb(raw) {
  if (raw === null || raw === undefined || raw === "") return DEFAULT_MEDIA_MIN_SIZE_MB;
  const number = Number(raw);
  if (!Number.isFinite(number)) return DEFAULT_MEDIA_MIN_SIZE_MB;
  return Math.min(MAX_MEDIA_MIN_SIZE_MB, Math.max(0, Math.round(number)));
}

function normalizeMediaAllowTs(raw) {
  return raw !== false;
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

function normalizeSessionSiteMap(raw) {
  const out = {};
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return out;
  let count = 0;
  for (const [k, v] of Object.entries(raw)) {
    if (v !== true) continue;
    const host = normalizeSiteHostname(k);
    if (!host || Object.prototype.hasOwnProperty.call(out, host)) continue;
    out[host] = true;
    count++;
    if (count >= SESSION_BROWSER_SITES_CAP) break;
  }
  return out;
}

function hasSessionStorage() {
  return typeof chrome !== "undefined"
    && !!chrome.storage
    && !!chrome.storage.session
    && typeof chrome.storage.session.get === "function"
    && typeof chrome.storage.session.set === "function";
}

function peekSessionBrowserSites() {
  if (sessionBrowserSitesMap) return Object.keys(sessionBrowserSitesMap);
  if (!hasSessionStorage()) return Object.keys(sessionBrowserSitesFallback);
  return [];
}

async function getSessionBrowserSites() {
  if (sessionBrowserSitesMap) return Object.keys(sessionBrowserSitesMap);
  if (!hasSessionStorage()) {
    sessionBrowserSitesMap = Object.assign({}, sessionBrowserSitesFallback);
    return Object.keys(sessionBrowserSitesMap);
  }
  if (!sessionBrowserSitesLoad) {
    sessionBrowserSitesLoad = (async () => {
      let raw = null;
      try {
        const data = await chrome.storage.session.get(SESSION_BROWSER_SITES_KEY);
        raw = data && data[SESSION_BROWSER_SITES_KEY];
      } catch (_) {
        raw = sessionBrowserSitesFallback;
      }
      sessionBrowserSitesMap = normalizeSessionSiteMap(raw);
      return Object.keys(sessionBrowserSitesMap);
    })();
  }
  return sessionBrowserSitesLoad;
}

async function broadcastSessionBrowserSites(sites) {
  try {
    if (typeof chrome === "undefined" || !chrome.tabs || typeof chrome.tabs.query !== "function") return;
    if (typeof chrome.tabs.sendMessage !== "function") return;
    const tabs = await chrome.tabs.query({});
    const payload = { type: "gannet-session-sites-changed", sites: Array.isArray(sites) ? sites.slice() : [] };
    for (const tab of tabs || []) {
      if (!tab || typeof tab.id !== "number" || tab.id < 0) continue;
      try {
        const pending = chrome.tabs.sendMessage(tab.id, payload);
        if (pending && typeof pending.catch === "function") pending.catch(() => {});
      } catch (_) {}
    }
  } catch (_) {}
}

async function setSessionBrowserSite(rawHost, enabled) {
  const host = normalizeSiteHostname(rawHost);
  if (!host) return peekSessionBrowserSites();
  await getSessionBrowserSites();
  const next = Object.assign({}, sessionBrowserSitesMap || {});
  if (enabled) {
    if (!Object.prototype.hasOwnProperty.call(next, host)) {
      const keys = Object.keys(next);
      if (keys.length >= SESSION_BROWSER_SITES_CAP) {
        delete next[keys[0]];
      }
    }
    next[host] = true;
  } else {
    delete next[host];
  }
  sessionBrowserSitesMap = normalizeSessionSiteMap(next);
  sessionBrowserSitesLoad = Promise.resolve(Object.keys(sessionBrowserSitesMap));
  if (hasSessionStorage()) {
    try {
      await chrome.storage.session.set({ [SESSION_BROWSER_SITES_KEY]: Object.assign({}, sessionBrowserSitesMap) });
    } catch (_) {
      sessionBrowserSitesFallback = Object.assign({}, sessionBrowserSitesMap);
    }
  } else {
    sessionBrowserSitesFallback = Object.assign({}, sessionBrowserSitesMap);
  }
  const sites = Object.keys(sessionBrowserSitesMap);
  if (captureRules) {
    captureRules.sessionBrowserSites = sites.slice();
  }
  await broadcastSessionBrowserSites(sites);
  return sites;
}

if (typeof chrome !== "undefined" && chrome.storage && chrome.storage.onChanged && typeof chrome.storage.onChanged.addListener === "function") {
  chrome.storage.onChanged.addListener((changes, areaName) => {
    if (areaName === "session" && changes && changes.siteBrowserUntilRestart) {
      sessionBrowserSitesMap = normalizeSessionSiteMap(changes.siteBrowserUntilRestart.newValue);
      sessionBrowserSitesLoad = Promise.resolve(Object.keys(sessionBrowserSitesMap));
      const sites = Object.keys(sessionBrowserSitesMap);
      if (captureRules) {
        captureRules.sessionBrowserSites = sites.slice();
      }
      void broadcastSessionBrowserSites(sites);
    }
  });
}

function defaultCaptureRules() {
  return {
    types: new Set(DEFAULT_CAPTURE_TYPES),
    excludedSites: [],
    excludedAddresses: [],
    sessionBrowserSites: [],
    mediaPanelMinSizeMb: DEFAULT_MEDIA_MIN_SIZE_MB,
    mediaPanelAllowTs: false,
    forceKey: DEFAULT_FORCE_KEY,
    preventKey: DEFAULT_PREVENT_KEY,
    fetchedAt: 0
  };
}

function normalizeCaptureRules(raw) {
  const source = raw && typeof raw === "object" ? raw : {};
  const types = Array.isArray(source.fileTypes) ? source.fileTypes : DEFAULT_CAPTURE_TYPES;
  return {
    types: new Set(types.map(normalizeCaptureType).filter(Boolean)),
    excludedSites: Array.isArray(source.excludedSites)
      ? source.excludedSites.map(normalizeRuleText).filter(Boolean).slice(0, 512)
      : [],
    excludedAddresses: Array.isArray(source.excludedAddresses)
      ? source.excludedAddresses.map(normalizeRuleText).filter(Boolean).slice(0, 512)
      : [],
    sessionBrowserSites: [],
    mediaPanelMinSizeMb: normalizeMediaMinSizeMb(source.mediaPanelMinSizeMb),
    mediaPanelAllowTs: normalizeMediaAllowTs(source.mediaPanelAllowTs),
    ...resolveSpecialKeys(
      source.forceKey == null ? DEFAULT_FORCE_KEY : source.forceKey,
      source.preventKey == null ? DEFAULT_PREVENT_KEY : source.preventKey),
    fetchedAt: Number(source.fetchedAt) || 0
  };
}

function peekCaptureRules() {
  return captureRules || null;
}

async function ensureCaptureRules() {
  if (!captureRules) {
    if (!captureRulesLoad) {
      captureRulesLoad = (async () => {
        let stored = null;
        try {
          const data = await chrome.storage.local.get(CAPTURE_RULES_KEY);
          stored = data && data[CAPTURE_RULES_KEY];
        } catch (_) {
          // Storage may be unavailable in a restricted profile; defaults still work.
        }
        const loaded = normalizeCaptureRules(stored);
        loaded.sessionBrowserSites = await getSessionBrowserSites();
        captureRules = loaded;
        return captureRules;
      })();
    }
    await captureRulesLoad;
  }
  const sessionSites = await getSessionBrowserSites();
  if (captureRules) captureRules.sessionBrowserSites = sessionSites.slice();
  return captureRules;
}

async function getCaptureRules() {
  const current = await ensureCaptureRules();
  if (current.fetchedAt && Date.now() - current.fetchedAt < CAPTURE_RULES_TTL_MS) {
    return current;
  }
  if (captureRulesRetryAt && Date.now() < captureRulesRetryAt) return current;
  if (captureRulesFetch) return captureRulesFetch;

  captureRulesFetch = (async () => {
    let next = null;
    try {
      const reply = await Promise.race([
        chrome.runtime.sendNativeMessage("com.gannet.host", { type: "gannet-config" }),
        new Promise((resolve) => setTimeout(() => resolve(null), 1500))
      ]);
      if (reply && reply.ok) {
        next = normalizeCaptureRules({
          // A null list means settings.json did not override the defaults.
          // An empty array is authoritative and disables automatic capture.
          fileTypes: Array.isArray(reply.fileTypes) ? reply.fileTypes : null,
          excludedSites: reply.excludedSites,
          excludedAddresses: reply.excludedAddresses,
          mediaPanelMinSizeMb: reply.mediaPanelMinSizeMb,
          mediaPanelAllowTs: reply.mediaPanelAllowTs,
          forceKey: reply.forceCaptureKey,
          preventKey: reply.preventCaptureKey,
          fetchedAt: Date.now()
        });
      }
    } catch (_) {
      // Native host unavailable: keep the last persisted/default policy.
    }

    if (next) {
      next.sessionBrowserSites = (captureRules && Array.isArray(captureRules.sessionBrowserSites))
        ? captureRules.sessionBrowserSites.slice()
        : peekSessionBrowserSites();
      captureRules = next;
      captureRulesRetryAt = 0;
      try {
        await chrome.storage.local.set({
          [CAPTURE_RULES_KEY]: {
            fileTypes: Array.from(next.types),
            excludedSites: next.excludedSites,
            excludedAddresses: next.excludedAddresses,
            mediaPanelMinSizeMb: next.mediaPanelMinSizeMb,
            mediaPanelAllowTs: next.mediaPanelAllowTs,
            forceKey: next.forceKey,
            preventKey: next.preventKey,
            fetchedAt: next.fetchedAt
          }
        });
      } catch (_) {
        // The in-memory policy is enough for this worker lifetime.
      }
    } else {
      captureRulesRetryAt = Date.now() + CAPTURE_RULES_RETRY_MS;
    }
    captureRulesFetch = null;
    return captureRules;
  })();
  return captureRulesFetch;
}

function peekCapturePaused() {
  return capturePausedState;
}

function isCapturePaused() {
  if (capturePausedState !== null) return Promise.resolve(capturePausedState);
  if (!capturePausedLoad) {
    capturePausedLoad = (chrome.storage && chrome.storage.local && typeof chrome.storage.local.get === "function"
      ? chrome.storage.local.get(CAPTURE_PAUSED_KEY)
      : Promise.resolve({}))
      .then((data) => {
        capturePausedState = !!(data && data[CAPTURE_PAUSED_KEY] === true);
        return capturePausedState;
      })
      .catch(() => {
        capturePausedState = false;
        return false;
      });
  }
  return capturePausedLoad;
}

async function setCapturePaused(paused) {
  capturePausedState = !!paused;
  capturePausedLoad = Promise.resolve(capturePausedState);
  try {
    if (chrome.storage && chrome.storage.local && typeof chrome.storage.local.set === "function") {
      await chrome.storage.local.set({ [CAPTURE_PAUSED_KEY]: capturePausedState });
    }
  } catch (_) {}
  try {
    if (chrome.tabs && typeof chrome.tabs.query === "function") {
      const tabs = await chrome.tabs.query({});
      for (const tab of tabs || []) {
        if (!tab || typeof tab.id !== "number" || tab.id < 0) continue;
        refreshBadge(tab.id);
        if (chrome.tabs.sendMessage) {
          chrome.tabs.sendMessage(tab.id, { type: "gannet-paused-changed", paused: capturePausedState }).catch(() => {});
        }
      }
    }
  } catch (_) {}
  return capturePausedState;
}

function captureRulesReply(rules, paused = capturePausedState === true) {
  return {
    ok: true,
    fileTypes: Array.from(rules.types),
    excludedSites: rules.excludedSites.slice(),
    excludedAddresses: rules.excludedAddresses.slice(),
    sessionBrowserSites: (rules.sessionBrowserSites || []).slice(),
    mediaPanelMinSizeMb: rules.mediaPanelMinSizeMb,
    mediaPanelAllowTs: rules.mediaPanelAllowTs,
    forceCaptureKey: rules.forceKey,
    preventCaptureKey: rules.preventKey,
    paused: !!paused
  };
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

function excludedFromCapture(parsed, rules) {
  const host = parsed.hostname || "";
  if (rules.excludedSites.some((pattern) => siteMatches(pattern, host))) return true;
  if (Array.isArray(rules.sessionBrowserSites) && rules.sessionBrowserSites.some((pattern) => siteMatches(pattern, host))) return true;
  const url = parsed.href.toLowerCase();
  return rules.excludedAddresses.some((pattern) =>
    pattern.includes("*") || pattern.includes("?")
      // Address patterns are URL fragments; wrap them so an unanchored
      // wildcard pattern still matches inside the full URL.
      ? wildcardMatch(pattern, url) || wildcardMatch("*" + pattern + "*", url)
      : url.includes(pattern));
}

function extensionFromName(name) {
  let value = String(name || "").trim();
  if (!value) return "";
  const slash = Math.max(value.lastIndexOf("/"), value.lastIndexOf("\\"));
  if (slash >= 0) value = value.slice(slash + 1);
  const query = value.search(/[?#]/);
  if (query >= 0) value = value.slice(0, query);
  const dot = value.lastIndexOf(".");
  if (dot < 0 || dot === value.length - 1) return "";
  const ext = normalizeCaptureType(value.slice(dot + 1));
  return /[a-z]/.test(ext) ? ext : "";
}

function mimeExtension(mime) {
  const type = String(mime || "").split(";")[0].trim().toLowerCase();
  return CAPTURE_MIME_MAP[type] || "";
}

function isCapturableUrl(rawUrl, mime, suggestedName, rules, forceAttachment) {
  let parsed;
  try {
    parsed = new URL(rawUrl);
  } catch (_) {
    return false;
  }
  if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return false;
  if (isWhatsAppTraffic(rawUrl, parsed.hostname)) return false;
  const active = rules || defaultCaptureRules();
  if (excludedFromCapture(parsed, active)) return false;
  if (forceAttachment === true) return true;
  let type = extensionFromName(suggestedName);
  if (!type) type = extensionFromName(parsed.pathname);
  if (!type) type = mimeExtension(mime);
  return !!type && active.types.has(type);
}

function cleanMediaUrl(rawUrl) {
  try {
    const u = new URL(rawUrl);
    let changed = false;
    const chunkParams = [
      "bytestart", "byteend",
      "range",
      "rn", "sq",
      "alr", "rbuf", "rbuf_mins", "sync"
    ];
    for (const param of chunkParams) {
      if (u.searchParams.has(param)) {
        u.searchParams.delete(param);
        changed = true;
      }
    }
    // Also clean REST-style path segments e.g. /range/0-1048576/
    if (u.pathname.includes("/range/") || u.pathname.includes("/sq/") || u.pathname.includes("/rn/")) {
      const newPath = u.pathname.replace(/\/(range|sq|rn|bytestart|byteend)\/[^/]+/g, "");
      if (newPath !== u.pathname) {
        u.pathname = newPath;
        changed = true;
      }
    }
    return changed ? u.href : rawUrl;
  } catch (_) {
    return rawUrl;
  }
}

function mediaKey(url, stream) {
  try {
    const itagMatch = url.match(/[?&/]itag[=/](\d+)/);
    const idMatch = url.match(/[?&/]id[=/]([a-zA-Z0-9_-]+)/);
    const itag = itagMatch ? itagMatch[1] : "";
    const id = idMatch ? idMatch[1] : "";
    if (itag) return `yt:${id}:${itag}`;

    const isManifest = stream === "hls" || stream === "dash";
    const clean = isManifest ? url : cleanMediaUrl(url);
    const cu = new URL(clean);
    return `${stream || "prog"}:${cu.origin}${cu.pathname}`;
  } catch (_) {
    return url;
  }
}

function streamName(url) {
  try {
    const tgInfo = parseTelegramStreamInfo(url);
    if (tgInfo) {
      if (tgInfo.fileName) {
        const stem = tgInfo.fileName.replace(/\.[a-zA-Z0-9]{1,10}$/, "").trim();
        if (stem) return stem;
      }
      return "Telegram media";
    }
    const base = decodeURIComponent(new URL(url).pathname.split("/").pop() || "");
    const stem = base.replace(/\.(m3u8|mpd|mp4|webm|mkv|mov|mp3|m4a|aac|srt|vtt|sub|ass|pdf|doc|docx|xls|xlsx|ppt|pptx|txt|epub|zip|rar|7z|tar|gz|exe|apk)$/i, "");
    if (stem) return stem;
  } catch (_) { /* fall through */ }
  return "media";
}

function originOf(url) {
  try {
    const parsed = new URL(url);
    return parsed.protocol === "http:" || parsed.protocol === "https:" ? parsed.origin : "";
  } catch (_) {
    return "";
  }
}

// The browser's own cookie jar, filtered to the exact URL, is the only way an
// authenticated download can survive the handoff to Gannet. Never send a whole
// profile jar: scope, count, field sizes, and total bytes are all bounded.
// WP-M1: cookies/tabs are optional MV3 permissions. Feature-detect and degrade
// to a public-URL capture when the user has not granted them (never persist
// cookies to browser storage).
async function hasOptionalPermission(name) {
  try {
    if (!chrome.permissions || typeof chrome.permissions.contains !== "function") return true;
    return await chrome.permissions.contains({ permissions: [name] });
  } catch (_) { return false; }
}

async function requestAuthCapturePermission() {
  try {
    if (!chrome.permissions || typeof chrome.permissions.request !== "function") return false;
    return await chrome.permissions.request({ permissions: ["cookies"] });
  } catch (_) { return false; }
}

async function captureAuth(url) {
  const cacheKey = String(url || "");
  if (!(await hasOptionalPermission("cookies"))) {
    return { userAgent: navigator.userAgent, cookies: [] };
  }
  const now = Date.now();
  const cached = cacheKey ? cookieCache.get(cacheKey) : null;
  if (cached && now - cached.at < COOKIE_CACHE_MS) {
    return { userAgent: navigator.userAgent, cookies: cached.cookies };
  }
  let cookies = [];
  try {
    const raw = await chrome.cookies.getAll({ url });
    cookies = (Array.isArray(raw) ? raw : []).slice(0, 64).map((cookie) => ({
      name: String(cookie.name || "").slice(0, 256),
      value: String(cookie.value || "").slice(0, 4096),
      domain: String(cookie.domain || "").slice(0, 255),
      path: String(cookie.path || "/").slice(0, 1024),
      secure: !!cookie.secure,
      httpOnly: !!cookie.httpOnly,
      expirationDate: typeof cookie.expirationDate === "number" ? cookie.expirationDate : null
    }));
    while (cookies.length && JSON.stringify(cookies).length > 65536) cookies.pop();
  } catch (_) {
    cookies = [];
  }
  if (cacheKey) {
    cookieCache.set(cacheKey, { at: now, cookies });
    while (cookieCache.size > 64) cookieCache.delete(cookieCache.keys().next().value);
  }
  return { userAgent: navigator.userAgent, cookies };
}

function isMediaFragment(probe) {
  if (/\.(ts|m4s|m4v-frag|mp4-frag)(?:$|[?#/&=])/i.test(probe)) return true;
  if (/[\b_/](seg|segment|chunk|frag|sq)[-_0-9]+/i.test(probe)) return true;
  if (probe.includes("/range/") || probe.includes("&range=") || probe.includes("?range=")) return true;
  if (/\/vid\/(avc1|audio|mp4v)\//i.test(probe) || probe.includes("/vid/avc1/") || probe.includes("/vid/audio/")) return true;
  if (/\/(init|chunk)[-_0-9]*\.(mp4|m4s)/i.test(probe)) return true;
  return false;
}

const URL_FILENAME_QUERY_KEYS = ["filename", "file_name", "file", "name", "fn", "f", "doc", "title"];

function urlExtTail(value) {
  const clean = String(value || "").trim().replace(/^["']|["']$/g, "");
  if (!clean) return "";
  const noQuery = clean.split(/[?#]/)[0].replace(/\/+$/, "");
  const slash = Math.max(noQuery.lastIndexOf("/"), noQuery.lastIndexOf("\\"));
  return (slash >= 0 ? noQuery.slice(slash + 1) : noQuery).toLowerCase();
}

function matchUrlExt(url, extRe) {
  try {
    const parsed = new URL(url);
    const tail = urlExtTail(parsed.pathname);
    if (tail && extRe.test(tail)) return true;
    for (const key of URL_FILENAME_QUERY_KEYS) {
      const val = parsed.searchParams.get(key);
      if (!val) continue;
      let decoded = val;
      try { decoded = decodeURIComponent(val); } catch (_) {}
      const qTail = urlExtTail(decoded);
      if (qTail && extRe.test(qTail)) return true;
    }
    const rcd = parsed.searchParams.get("response-content-disposition") || parsed.searchParams.get("content-disposition");
    if (rcd) {
      const match = rcd.match(/filename\*?\s*=\s*(?:UTF-8'')?["']?([^"';]+)/i);
      if (match && match[1]) {
        let decoded = match[1];
        try { decoded = decodeURIComponent(match[1]); } catch (_) {}
        const rcdTail = urlExtTail(decoded);
        if (rcdTail && extRe.test(rcdTail)) return true;
      }
    }
  } catch (_) {}
  return false;
}

function streamKind(url) {
  try {
    const probe = (new URL(url).pathname + new URL(url).search).toLowerCase();
    // Exclude voice search UI sounds, web assets, and analytics
    if (probe.includes("/search/audio/") || probe.includes("/s/search/audio/") || probe.includes("/ui/sounds/")) return "";
    if (probe.includes("sabr=1") || probe.includes("&sabr=") || probe.includes("/sabr/")) return "";
    if (probe.includes("google-analytics") || probe.includes("/telemetry/") || probe.includes("/beacon/")) return "";

    if (/\.m3u8(?:$|[?#/&=])/i.test(probe)) return "hls";
    if (/\.mpd(?:$|[?#/&=])/i.test(probe)) return "dash";
    if (/master[_-].*\.(mpd|m3u8)/i.test(probe)) return probe.includes("mpd") ? "dash" : "hls";
    if (isMediaFragment(probe)) return ""; // skip fragments; master manifest or full video handles the stream
    if (isTelegramSwUrl(url)) {
      const tgInfo = parseTelegramStreamInfo(url);
      if (tgInfo && tgInfo.mimeType) {
        if (tgInfo.mimeType.startsWith("audio/")) return "music";
        if (tgInfo.mimeType.startsWith("video/")) return "video";
      }
      if (/\/(?:[a-z]+\/)?(?:stream|progressive)\//i.test(probe)) return "video";
    }
    if (matchUrlExt(url, VIDEO_EXT) || probe.includes("videoplayback")) return "video";
    if (matchUrlExt(url, AUDIO_EXT)) return "music";
    if (matchUrlExt(url, SUB_EXT)) return "sub";
    if (matchUrlExt(url, DOC_EXT)) return "doc";
    if (matchUrlExt(url, ARCHIVE_EXT)) return "archive";
    if (matchUrlExt(url, PROGRAM_EXT)) return "file";
  } catch (_) { /* not a media URL */ }
  return "";
}

function recordStream(key, store, item) {
  if (!item || !item.url) return;
  const list = store.get(key) || [];
  const isManifest = item.stream === "hls" || item.stream === "dash";
  const cleanedUrl = isManifest ? item.url : cleanMediaUrl(item.url);
  const targetKey = mediaKey(item.url, item.stream);
  const existing = list.find((entry) => mediaKey(entry.url, entry.stream) === targetKey);
  if (existing) {
    if (item.size && item.size > (existing.size || 0)) {
      existing.size = item.size;
    }
    if (typeof item.at === "number") {
      existing.at = item.at;
    }
    existing.url = cleanedUrl;
    persistStreams();
    return;
  }
  list.push({
    ...item,
    url: cleanedUrl,
    key: targetKey
  });
  store.set(key, list.slice(-STREAM_CAP));
  persistStreams();
  console.info("[Gannet] capture", item.kind, item.stream || "progressive", targetKey);
}

function getStreamsForTab(tabId, tabUrl) {
  const origin = originOf(tabUrl || "");
  const items = [];
  const seen = new Set();
  const now = Date.now();
  const tabStreams = (typeof tabId === "number" && tabId >= 0 ? streamsByTab.get(tabId) : null) || [];
  const originStreams = origin ? streamsByOrigin.get(origin) || [] : [];
  for (const item of tabStreams) {
    if (!item || !item.url || seen.has(item.url)) continue;
    seen.add(item.url);
    items.push(item);
  }
  for (const item of originStreams) {
    if (!item || !item.url || seen.has(item.url)) continue;
    if (typeof item.at === "number" && now - item.at > ORIGIN_STREAM_TTL_MS) continue;
    seen.add(item.url);
    items.push(item);
  }
  return items;
}

function refreshBadge(tabId) {
  if (tabId < 0) return;
  const count = (streamsByTab.get(tabId) || []).length;
  const paused = capturePausedState === true;
  const text = paused ? (count ? String(count) : "OFF") : (count ? String(count) : "");
  const color = paused ? "#d97706" : "#0f766e";
  chrome.action.setBadgeText({ tabId, text }).catch(() => {});
  chrome.action.setBadgeBackgroundColor({ color }).catch(() => {});
}

function record(details, item) {
  if (!item || !item.url) return;
  if (details.tabId >= 0) {
    recordStream(details.tabId, streamsByTab, item);
    refreshBadge(details.tabId);
    return;
  }
  const origin = originOf(details.initiator || details.documentUrl || details.url);
  if (origin) recordStream(origin, streamsByOrigin, { ...item, at: Date.now() });
}

function observeStream(details) {
  if (details.type === "main_frame") {
    let changed = false;
    if (details.tabId >= 0) {
      changed = streamsByTab.delete(details.tabId) || changed;
    }
    const origin = originOf(details.url || "");
    if (origin) {
      changed = streamsByOrigin.delete(origin) || changed;
    }
    if (changed) persistStreams();
    if (details.tabId >= 0) refreshBadge(details.tabId);
    return;
  }
  const url = details.url;
  const initiator = details.initiator || details.documentUrl || "";
  if (!url || isWhatsAppTraffic(url, initiator)) return;
  const kind = streamKind(url);
  if (kind) {
    const isStream = kind === "dash" || kind === "hls";
    const targetUrl = isStream ? url : cleanMediaUrl(url);
    let size = 0;
    const clenMatch = url.match(/[?&/]clen[=/](\d+)/);
    if (clenMatch) size = parseInt(clenMatch[1], 10) || 0;
    if (!size) {
      const tgInfo = parseTelegramStreamInfo(url);
      if (tgInfo && tgInfo.size > 0) size = tgInfo.size;
    }
    record(details, {
      url: targetUrl,
      stream: isStream ? kind : "",
      kind: isStream ? "stream" : kind,
      size,
      name: streamName(targetUrl)
    });
  }
}

function observeManifestResponse(details) {
  if (details.statusCode && (details.statusCode < 200 || details.statusCode >= 300)) return;
  const url = details.url;
  const initiator = details.initiator || details.documentUrl || "";
  if (!url || isWhatsAppTraffic(url, initiator)) return;
  const headers = details.responseHeaders || [];
  const getHeader = (name) => {
    const h = headers.find((x) => (x.name || "").toLowerCase() === name.toLowerCase());
    return h ? (h.value || "") : "";
  };

  const contentType = getHeader("content-type").toLowerCase();
  const contentLengthStr = getHeader("content-length");
  const contentRangeStr = getHeader("content-range");

  let size = 0;
  if (contentRangeStr) {
    const match = contentRangeStr.match(/\/([0-9]+)/);
    if (match) size = parseInt(match[1], 10) || 0;
  }
  if (!size && contentLengthStr) {
    size = parseInt(contentLengthStr, 10) || 0;
  }
  if (!size && details.url.includes("videoplayback")) {
    const clenMatch = details.url.match(/[?&/]clen[=/](\d+)/);
    if (clenMatch) size = parseInt(clenMatch[1], 10) || 0;
  }
  if (!size) {
    const tgInfo = parseTelegramStreamInfo(details.url);
    if (tgInfo && tgInfo.size > 0) size = tgInfo.size;
  }

  const mimeType = contentType.split(";")[0].trim();
  const isNonMediaMime = Boolean(mimeType) && (
    mimeType.startsWith("image/") ||
    mimeType === "application/json" ||
    mimeType.endsWith("+json") ||
    mimeType === "text/html" ||
    mimeType === "text/css" ||
    mimeType === "text/javascript" ||
    mimeType === "application/javascript" ||
    mimeType === "application/x-javascript"
  );
  const isHlsManifest = contentType.includes("mpegurl") || contentType.includes("vnd.apple") || (!isNonMediaMime && /\.m3u8(?:$|[?#/&=])/i.test(url));
  const isDashManifest = contentType.includes("dash+xml") || contentType.includes("dash.mpd") || contentType.includes("application/dash") || (!isNonMediaMime && /\.mpd(?:$|[?#/&=])/i.test(url));
  if (!isHlsManifest && !isDashManifest && isMediaFragment(url.toLowerCase())) return;
  let stream = "";
  let kind = "";

  if (isHlsManifest) {
    stream = "hls";
    kind = "stream";
  } else if (isDashManifest) {
    stream = "dash";
    kind = "stream";
  } else if (contentType.startsWith("video/") || (!isNonMediaMime && (matchUrlExt(url, VIDEO_EXT) || url.includes("videoplayback") || (urlHostMatches(url, "cdninstagram.com") && url.includes("/v/")) || (urlHostMatches(url, "fbcdn.net") && url.includes("/v/"))))) {
    // Progressive video (e.g. Instagram Reels, Facebook, MP4s, direct video)
    if (size > 0 && size < 50_000) return; // filter tiny icons / trackers
    stream = "";
    kind = "video";
  } else if (contentType.startsWith("audio/") || (!isNonMediaMime && matchUrlExt(url, AUDIO_EXT))) {
    if (size > 0 && size < 20_000) return;
    stream = "";
    kind = "music";
  } else if (contentType.includes("vtt") || contentType.includes("subrip") || contentType.includes("ttml") || (!isNonMediaMime && matchUrlExt(url, SUB_EXT))) {
    stream = "";
    kind = "sub";
  } else if (contentType.includes("pdf") || (!isNonMediaMime && matchUrlExt(url, DOC_EXT))) {
    stream = "";
    kind = "doc";
  } else if (contentType.includes("zip") || contentType.includes("compressed") || (!isNonMediaMime && matchUrlExt(url, ARCHIVE_EXT))) {
    stream = "";
    kind = "archive";
  } else if (!isNonMediaMime && matchUrlExt(url, PROGRAM_EXT)) {
    stream = "";
    kind = "file";
  }

  if (!kind) return;

  const targetUrl = stream === "" ? cleanMediaUrl(url) : url;
  record(details, {
    url: targetUrl,
    stream,
    kind,
    size,
    name: streamName(targetUrl)
  });
}

chrome.webRequest.onBeforeRequest.addListener(observeStream, {
  urls: ["http://*/*", "https://*/*"]
});
chrome.webRequest.onHeadersReceived.addListener(observeManifestResponse, {
  urls: ["http://*/*", "https://*/*"],
  types: ["xmlhttprequest", "media", "other", "sub_frame", "main_frame"]
}, ["responseHeaders"]);
// Record any response declaring Content-Disposition: attachment so the
// downloads.onCreated path can hand extensionless authenticated files to
// Gannet. Deliberately a separate listener: the media classifier does not
// cover the download case and must not grow one either.
chrome.webRequest.onHeadersReceived.addListener((details) => {
  if (!details || typeof details.url !== "string") return;
  const initiator = details.initiator || details.documentUrl || "";
  if (isWhatsAppTraffic(details.url, initiator)) return;
  const headers = Array.isArray(details.responseHeaders) ? details.responseHeaders : [];
  for (const h of headers) {
    if (h && /content-disposition/i.test(String(h.name || "")) && /attachment/i.test(String(h.value || ""))) {
      noteAttachment(details.url, initiator);
      return;
    }
  }
}, {
  urls: ["http://*/*", "https://*/*"]
}, ["responseHeaders"]);
chrome.tabs.onUpdated.addListener((tabId, changeInfo) => {
  if (changeInfo.status === "loading" && changeInfo.url) {
    streamsByTab.delete(tabId);
    persistStreams();
    refreshBadge(tabId);
  }
});
chrome.tabs.onRemoved.addListener((tabId) => {
  streamsByTab.delete(tabId);
  fallbackTabs.delete(tabId);
  persistStreams();
});

function isNonWhatsAppHttpTab(url) {
  if (typeof url !== "string" || !/^https?:/i.test(url)) return false;
  return !isWhatsAppTraffic(url, "");
}

async function injectConnectorsIntoOpenTabs() {
  if (typeof chrome === "undefined" || !chrome.tabs || !chrome.scripting || typeof chrome.scripting.executeScript !== "function") {
    return;
  }
  try {
    // Without the optional "tabs" permission, a URL-filtered query is not
    // guaranteed; fall back to an unfiltered query so injection still works.
    let tabs;
    try { tabs = await chrome.tabs.query({ url: ["http://*/*", "https://*/*"] }); }
    catch (_) { tabs = await chrome.tabs.query({}); }
    for (const tab of tabs || []) {
      if (!tab || typeof tab.id !== "number" || tab.id < 0 || !isNonWhatsAppHttpTab(tab.url)) continue;
      // Inject cleanly into active non-WhatsApp tabs so existing pages (e.g. open Telegram Web tabs)
      // work immediately after extension install/reload without requiring a manual page refresh.
      chrome.scripting.executeScript({
        target: { tabId: tab.id, allFrames: true },
        world: "MAIN",
        files: ["webapp_download_main.js"]
      }).catch(() => {});
      chrome.scripting.executeScript({
        target: { tabId: tab.id, allFrames: true },
        world: "ISOLATED",
        files: ["special-keys.js", "takeover.js"]
      }).catch(() => {});
    }
  } catch (_) {}
}

function ensureDownloadContextMenu() {
  if (typeof chrome === "undefined" || !chrome.contextMenus) return;
  try {
    chrome.contextMenus.remove("gannet-download-link", () => {
      void chrome.runtime.lastError;
      chrome.contextMenus.create({
        id: "gannet-download-link",
        title: "Download with Gannet",
        contexts: ["link"]
      }, () => {
        if (chrome.runtime.lastError) {
          chrome.contextMenus.update("gannet-download-link", {
            title: "Download with Gannet",
            contexts: ["link"]
          }, () => {
            void chrome.runtime.lastError;
          });
        }
      });
    });
  } catch (_) {}
}

function getManifestVersion() {
  try {
    if (typeof chrome !== "undefined" && chrome.runtime && typeof chrome.runtime.getManifest === "function") {
      const manifest = chrome.runtime.getManifest();
      return manifest && typeof manifest.version === "string" ? manifest.version : "";
    }
  } catch (_) {}
  return "";
}

function sendBridgeHello() {
  try {
    if (typeof chrome === "undefined" || !chrome.runtime) return;
    const extensionId = typeof chrome.runtime.id === "string" ? chrome.runtime.id : "";
    const version = getManifestVersion();
    const pending = sendBridgeNative({
      type: "hello",
      extensionId,
      version
    });
    if (pending && typeof pending.catch === "function") {
      pending.catch(() => {});
    }
  } catch (_) {}
}

chrome.runtime.onInstalled.addListener(() => {
  void isCapturePaused();
  ensureDownloadContextMenu();
  void injectConnectorsIntoOpenTabs();
  sendBridgeHello();
});

if (typeof chrome !== "undefined" && chrome.runtime && chrome.runtime.onStartup) {
  chrome.runtime.onStartup.addListener(() => {
    void isCapturePaused();
    ensureDownloadContextMenu();
    void injectConnectorsIntoOpenTabs();
    sendBridgeHello();
  });
}

// Dev diagnostics: report outcome to debug console without mutating real tab titles
async function report(tabId, outcome) {
  console.debug("[Gannet background]", { tabId, outcome });
}

function captureSourceBrowser() {
  try {
    return chrome.runtime.getURL("").startsWith("moz-extension:") ? "firefox" : "chromium";
  } catch (_) {
    return "native";
  }
}

function captureEnvelope(type, payload) {
  const messageId = globalThis.crypto && typeof crypto.randomUUID === "function"
    ? crypto.randomUUID()
    : "xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx".replace(/[xy]/g, (ch) => {
      const value = Math.floor(Math.random() * 16);
      return (ch === "x" ? value : (value & 3) | 8).toString(16);
    });
  return {
    protocolVersion: 1,
    messageId,
    timestampUtc: new Date().toISOString(),
    type,
    sourceBrowser: captureSourceBrowser(),
    payload
  };
}

async function sendNativeCapture(envelope) {
  const bytes = new TextEncoder().encode(JSON.stringify(envelope));
  if (bytes.length > 256 * 1024) return { ok: false, error: "ERR_FRAME_TOO_LARGE" };
  try {
    const reply = await chrome.runtime.sendNativeMessage("com.gannet.host", envelope);
    return reply || { ok: false, error: "empty host reply" };
  } catch (err) {
    return { ok: false, error: friendlyHostError(err) };
  }
}

async function sendCapture(item, tabId, source) {
  const auth = await captureAuth(item.url);
  const name = item.name ? sanitizeFileName(item.name) : downloadName(item.url);
  const payload = {
    url: item.url,
    referrer: item.referrer || "",
    name,
    kind: item.kind || captureKind(name, item.url, ""),
    userAgent: auth.userAgent,
    cookies: auth.cookies
  };
  // 0.5.4 intake label: the shell only buffering-gates unlabelled captures,
  // so an explicit action/link never waits and a browser takeover can be
  // checked against its real DownloadItem startTime.
  if (source) payload.source = source;
  if (item.browserStartedAt) payload.browserStartedAt = item.browserStartedAt;
  if (Number.isInteger(item.browserDownloadId)) payload.browserDownloadId = item.browserDownloadId;
  if (typeof item.fileSize === "number" && item.fileSize > 0) payload.fileSize = item.fileSize;
  if (item.mime) payload.mime = item.mime;
  if (typeof item.stream === "string" && /^(hls|dash|youtube|ytdl)$/i.test(item.stream)) {
    payload.stream = item.stream.toLowerCase();
    if (typeof item.dashVideoId === "string") payload.dashVideoId = item.dashVideoId;
    if (typeof item.dashAudioId === "string") payload.dashAudioId = item.dashAudioId;
    if (typeof item.dashTextId === "string") payload.dashTextId = item.dashTextId;
  }
  const type = payload.stream ? "CaptureMediaStreamRequest" : "CaptureDownloadRequest";
  return sendNativeCapture(captureEnvelope(type, payload));
}

async function sendStagedCapture(item) {
  const name = item.name ? sanitizeFileName(item.name) : "file";
  const defaultReferrer = item.source === "whatsapp"
    ? "https://web.whatsapp.com/"
    : (item.source === "telegram" ? "https://web.telegram.org/" : "https://browser.download/");
  const payload = {
    type: "gannet-staged",
    url: item.url,
    referrer: item.referrer || defaultReferrer,
    name,
    kind: item.kind || captureKind(name, item.url, item.mime || ""),
    stagedFilePath: item.stagedFilePath,
    fileSize: item.fileSize || 0,
    mime: item.mime || "",
    source: item.source || "browser"
  };
  return sendNativeCapture(captureEnvelope("CaptureDownloadRequest", payload));
}

async function triggerTelegramStreamInTab(tabId, items) {
  if (typeof tabId !== "number" || tabId < 0 || !chrome.tabs || typeof chrome.tabs.sendMessage !== "function") {
    return { ok: false, error: "Active Telegram tab unavailable" };
  }
  const msg = {
    type: "gannet-trigger-browser-stream",
    items: items.map((it) => ({ url: it.url, name: it.name || "" }))
  };
  return new Promise((resolve) => {
    let settled = false;
    const done = (res) => {
      if (settled) return;
      settled = true;
      resolve(res || { ok: false, error: "No response from Telegram tab" });
    };
    try {
      const maybePromise = chrome.tabs.sendMessage(tabId, msg, { frameId: 0 }, (reply) => {
        if (chrome.runtime && chrome.runtime.lastError) {
          done({ ok: false, error: chrome.runtime.lastError.message || "Tab stream trigger failed" });
          return;
        }
        done(reply);
      });
      if (maybePromise && typeof maybePromise.then === "function") {
        maybePromise.then(done).catch((err) => done({ ok: false, error: (err && err.message) || "Tab stream trigger failed" }));
      }
    } catch (err) {
      done({ ok: false, error: (err && err.message) || "Tab stream trigger failed" });
    }
  });
}

async function resolveTelegramTabId(sender, explicitTabId) {
  if (sender && sender.tab && typeof sender.tab.id === "number" && sender.tab.id >= 0) {
    return sender.tab.id;
  }
  if (typeof explicitTabId === "number" && explicitTabId >= 0) {
    return explicitTabId;
  }
  try {
    if (chrome.tabs && typeof chrome.tabs.query === "function") {
      const tabs = await chrome.tabs.query({ active: true, currentWindow: true });
      if (Array.isArray(tabs) && tabs[0] && typeof tabs[0].id === "number") {
        return tabs[0].id;
      }
    }
  } catch (_) {}
  return -1;
}

async function onCapture(tabId, url, referrer, source, linkHint) {
  // Explicit action/link menus may send any http(s) URL; the host rejects
  // non-absolute values, so this path does not apply the automatic filter.
  if (!url) return { ok: false, error: "no url" };
  try {
    const name = downloadName(url, linkHint);
    if (isTelegramSwUrl(url)) {
      const targetTabId = typeof tabId === "number" && tabId >= 0 ? tabId : await resolveTelegramTabId(null, -1);
      return await triggerTelegramStreamInTab(targetTabId, [{ url, name }]);
    }
    const reply = await sendCapture({ url, referrer: referrer || "", name, kind: captureKind(name, url, "") }, tabId, source || "link");
    await report(tabId, "sent " + !!reply.ok);
    return reply;
  } catch (err) {
    const message = friendlyHostError(err);
    await report(tabId, "err " + message);
    return { ok: false, error: message };
  }
}

// Panel size measurement. Identical requests share one host round trip, and a
// successful answer is cached so re-opening the menu costs nothing. This is a
// read-only probe: it never forwards a capture to the shell.
async function measureMedia(message, sender) {
  const url = typeof message.url === "string" ? message.url.trim() : "";
  if (!/^https?:/i.test(url)) return { ok: false, error: "invalid url" };
  const stream = typeof message.stream === "string" ? message.stream.trim().toLowerCase() : "";
  if (stream !== "dash" && stream !== "hls") return { ok: false, error: "unsupported stream" };
  const videoId = stream === "dash" && typeof message.dashVideoId === "string" ? message.dashVideoId.slice(0, 128) : "";
  const audioId = typeof message.dashAudioId === "string" ? message.dashAudioId.slice(0, 2048) : "";
  const key = `${url}\n${videoId}\n${audioId}`;

  const cached = measureCache.get(key);
  if (cached && Date.now() - cached.at < MEASURE_CACHE_MS) return cached.reply;
  const inflight = measureInflight.get(key);
  if (inflight) return inflight;

  const task = (async () => {
    try {
      const auth = await captureAuth(url);
      const referrer = typeof message.referrer === "string" && /^https?:/i.test(message.referrer)
        ? message.referrer
        : ((sender && sender.tab && sender.tab.url) || "");
      const raw = await chrome.runtime.sendNativeMessage("com.gannet.host", {
        type: "gannet-measure",
        url,
        stream,
        dashVideoId: videoId,
        dashAudioId: audioId,
        referrer,
        userAgent: auth.userAgent,
        cookies: auth.cookies
      });
      if (raw && raw.ok && Number(raw.totalBytes) > 0) {
        const container = typeof raw.container === "string" ? raw.container.trim().toLowerCase() : "";
        return {
          ok: true,
          totalBytes: Math.round(Number(raw.totalBytes)),
          quality: typeof raw.quality === "string" ? raw.quality.slice(0, 64) : "",
          durationSec: Number(raw.durationSec) > 0 ? Number(raw.durationSec) : 0,
          container: container === "ts" || container === "mp4" ? container : ""
        };
      }
      // Surface the host's short error code only; it never contains tokens.
      return { ok: false, error: (raw && typeof raw.error === "string" && raw.error.length <= 64) ? raw.error : "measure failed" };
    } catch (_) {
      return { ok: false, error: "host unavailable" };
    }
  })();

  measureInflight.set(key, task);
  try {
    const reply = await task;
    if (reply.ok) {
      measureCache.set(key, { at: Date.now(), reply });
      while (measureCache.size > MEASURE_CACHE_CAP) measureCache.delete(measureCache.keys().next().value);
    }
    return reply;
  } finally {
    measureInflight.delete(key);
  }
}

chrome.action.onClicked.addListener((tab) => onCapture(tab && tab.id, tab && tab.url, "", "action"));

chrome.contextMenus.onClicked.addListener((info) => {
  if (info.menuItemId !== "gannet-download-link" || !info.linkUrl) return;
  onCapture(info.tabId, info.linkUrl, info.frameUrl || info.pageUrl || "", "link", info.linkText || info.selectionText || "");
});

function isWhatsAppBlob(item) {
  if (!item || typeof item.url !== "string") return false;
  if (!item.url.startsWith("blob:")) return false;
  if (urlHostMatches(item.url, "web.whatsapp.com") || urlHostMatches(item.url, "whatsapp.com") || urlHostMatches(item.url, "whatsapp.net")) return true;
  if (urlHostMatches(item.referrer, "web.whatsapp.com") || urlHostMatches(item.referrer, "whatsapp.com")) return true;
  return false;
}

function isTelegramDownload(item) {
  if (!item) return false;
  const url = String(item.finalUrl || item.url || "").toLowerCase();
  const isTg = urlHostMatches(url, "telegram.org") || urlHostMatches(url, "telesco.pe") || urlHostMatches(item.referrer, "telegram.org") || urlHostMatches(item.referrer, "telesco.pe");
  if (!isTg) return false;
  if (url.startsWith("blob:")) return true;
  if (/\/(?:[a-z]+\/)?(?:d|download|stream|progressive)\//i.test(url)) return true;
  return false;
}

function isTelegramBlob(item) {
  if (!item || typeof item.url !== "string") return false;
  if (!item.url.startsWith("blob:")) return false;
  if (urlHostMatches(item.url, "telegram.org") || urlHostMatches(item.url, "telesco.pe")) return true;
  if (urlHostMatches(item.referrer, "telegram.org") || urlHostMatches(item.referrer, "telesco.pe")) return true;
  return false;
}

function isCapturableBlob(item) {
  if (!item || typeof item.url !== "string") return false;
  if (!item.url.startsWith("blob:")) return false;
  const rawName = (item.filename ? item.filename.split(/[\\/]/).pop() : "").trim();
  const ext = extensionFromName(rawName) || (item.mime ? mimeExtension(item.mime) : "");
  if (!ext) return false;
  if (rawName && (/^[0-9a-fA-F-]{30,}$/.test(rawName) || /^[0-9a-fA-F]{24,}$/.test(rawName))) {
    if (!item.mime || !mimeExtension(item.mime)) return false;
  }
  return true;
}

function dataUrlExtension(item) {
  if (!item || typeof item.url !== "string" || !item.url.startsWith("data:")) return "";
  const rawName = (item.filename ? item.filename.split(/[\\/]/).pop() : "").trim();
  const byName = extensionFromName(rawName);
  if (byName) return byName;
  if (item.mime) {
    const byMime = mimeExtension(item.mime);
    if (byMime) return byMime;
  }
  const comma = item.url.indexOf(",");
  if (comma > 5) {
    const mediaType = item.url.slice(5, comma).split(";")[0].trim();
    const byDataMime = mimeExtension(mediaType);
    if (byDataMime) return byDataMime;
  }
  return "";
}

function isCapturableDataUrl(item, rules) {
  const ext = dataUrlExtension(item);
  if (!ext) return false;
  const active = rules || defaultCaptureRules();
  return active.types.has(ext);
}

function getBlobCleanName(item) {
  const rawName = (item && item.filename ? item.filename.split(/[\\/]/).pop() : "").trim();
  let defaultPrefix = isWhatsAppBlob(item)
    ? "whatsapp_media_"
    : (isTelegramBlob(item) ? "telegram_file_" : "download_");
  let nameToUse = rawName;
  if (!nameToUse || /^[0-9a-fA-F-]{24,}$/.test(nameToUse)) {
    nameToUse = defaultPrefix + (item ? item.id : "file");
  }
  let cleanName = sanitizeFileName(nameToUse);
  let ext = extensionFromName(cleanName);
  if (!ext && item && item.mime) {
    const guessed = mimeExtension(item.mime);
    if (guessed) {
      cleanName += "." + guessed;
      ext = guessed;
    }
  }
  cleanName = cleanName.replace(/[\\/:*?"<>|\r\n\t]+/g, "-").replace(/^[\s.\-_]+|[\s.\-_]+$/g, "").trim();
  if (cleanName.length > 120) {
    const extWithDot = ext ? ("." + ext) : "";
    cleanName = cleanName.slice(0, 120 - extWithDot.length) + extWithDot;
  }
  return cleanName || (defaultPrefix + (item ? item.id : "file") + (ext ? ("." + ext) : ""));
}

function sanitizeBrowserKeptName(rawName, fallbackUrl) {
  let candidate = typeof rawName === "string" ? rawName.trim() : "";
  if (candidate) {
    const slash = Math.max(candidate.lastIndexOf("/"), candidate.lastIndexOf("\\"));
    if (slash >= 0) candidate = candidate.slice(slash + 1).trim();
  }
  if (!candidate && fallbackUrl) {
    candidate = downloadName(fallbackUrl);
  }
  let clean = sanitizeFileName(candidate || "download");
  if (!clean) clean = "download";
  if (clean.length > 120) {
    clean = clean.slice(0, 120).trim() || "download";
  }
  return clean;
}

function normalizeBrowserKeptEntry(raw) {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return null;
  if (typeof raw.id !== "number" || !Number.isFinite(raw.id)) return null;
  if (typeof raw.reason !== "string" || !BROWSER_KEPT_REASONS.has(raw.reason)) return null;
  if (typeof raw.name !== "string") return null;
  return {
    id: raw.id,
    name: sanitizeBrowserKeptName(raw.name, ""),
    reason: raw.reason
  };
}

function normalizeBrowserKeptList(raw) {
  if (!Array.isArray(raw)) return [];
  const out = [];
  const seen = new Set();
  for (let i = 0; i < raw.length; i++) {
    const entry = normalizeBrowserKeptEntry(raw[i]);
    if (!entry || seen.has(entry.id)) continue;
    seen.add(entry.id);
    out.push(entry);
    if (out.length >= BROWSER_KEPT_CAP) break;
  }
  return out;
}

async function readBrowserKeptDownloadsRaw() {
  try {
    if (typeof chrome === "undefined" || !chrome.storage || !chrome.storage.local || typeof chrome.storage.local.get !== "function") {
      return [];
    }
    const data = await chrome.storage.local.get(BROWSER_KEPT_KEY);
    return normalizeBrowserKeptList(data && data[BROWSER_KEPT_KEY]);
  } catch (_) {
    return [];
  }
}

async function readBrowserKeptDownloads() {
  try {
    await browserKeptWriteChain;
  } catch (_) {}
  return readBrowserKeptDownloadsRaw();
}

function recordBrowserKeptDownload(item, rawName, reason) {
  if (!item || typeof item.id !== "number" || !Number.isFinite(item.id)) return Promise.resolve();
  if (item.incognito === true) return Promise.resolve();
  if (typeof reason !== "string" || !BROWSER_KEPT_REASONS.has(reason)) return Promise.resolve();
  const fallbackUrl = item.finalUrl || item.url || "";
  const entry = {
    id: item.id,
    name: sanitizeBrowserKeptName(rawName, fallbackUrl),
    reason
  };
  browserKeptWriteChain = browserKeptWriteChain.then(async () => {
    try {
      const current = await readBrowserKeptDownloadsRaw();
      if (current.some((row) => row.id === entry.id)) return;
      current.unshift(entry);
      const next = current.slice(0, BROWSER_KEPT_CAP);
      if (typeof chrome !== "undefined" && chrome.storage && chrome.storage.local && typeof chrome.storage.local.set === "function") {
        await chrome.storage.local.set({ [BROWSER_KEPT_KEY]: next });
      }
    } catch (_) {
      // Tracking is best-effort and must never block download handling.
    }
  });
  return browserKeptWriteChain;
}

// Browser-native download start (Content-Disposition / download attribute or a
// missed link click). Provisionally cancel the browser copy before the host
// handoff so faster download managers cannot win the race; restart best-effort
// if Gannet rejects or is unreachable.
async function onBrowserDownload(item) {
  if (!item || typeof item.id !== "number" || item.byExtensionId) return;
  if (typeof item.url === "string" && item.url.startsWith("data:")) {
    // Staged data: URL download (e.g. client-generated SVG/image/file export).
    // Let the browser write the data payload to disk. When completed,
    // chrome.downloads.onChanged forwards it to Gannet shell.
    return;
  }
  if (item.url && item.url.startsWith("blob:")) {
    // Staged blob download (e.g. decrypted media from WhatsApp Web).
    // Let the browser write the blob to disk. When completed,
    // chrome.downloads.onChanged forwards it to Gannet shell.
    return;
  }
  if (isWhatsAppTraffic(item.url || item.finalUrl, item.referrer)) {
    return;
  }
  if (isTelegramDownload(item)) {
    return;
  }
  // Historical items must be remembered even when they are filtered out, so a
  // later worker start never re-examines them.
  if (item.state !== "in_progress") {
    await rememberDownloadId(item.id);
    return;
  }
  const startedAt = Date.parse(item.startTime);
  if (!Number.isFinite(startedAt) || Date.now() - startedAt > 60000) {
    console.info("[Gannet] download decision", JSON.stringify({
      decision: "ignored",
      reason: "stale",
      host: originOf(item.finalUrl || item.url || ""),
      attachment: attachmentNoted(item.finalUrl || "") || attachmentNoted(item.url || "")
    }));
    await rememberDownloadId(item.id);
    return;
  }
  if (handledDownloadIds && handledDownloadIds.has(item.id)) return;
  const seen = await loadHandledDownloadIds();
  if (seen.has(item.id)) return;

  let current = item;
  let url = current.finalUrl || current.url || "";
  const paused = peekCapturePaused();
  const isPaused = paused === null ? await isCapturePaused() : paused;
  let rules = peekCaptureRules();
  const attachmentFor = (u) => attachmentNoted(u);
  let attachment = attachmentFor(url) || attachmentFor(current.finalUrl || "");
  if (isPaused) {
    if (!rules) rules = await ensureCaptureRules();
    const rulesWithoutExclusions = Object.assign({}, rules, {
      excludedSites: [],
      excludedAddresses: [],
      sessionBrowserSites: []
    });
    if (isCapturableUrl(url, current.mime, current.filename, rulesWithoutExclusions, attachment)) {
      const pausedRawName = current.filename ? current.filename.split(/[\\/]/).pop() : "";
      void recordBrowserKeptDownload(current, pausedRawName, "paused");
    }
    console.info("[Gannet] download decision", JSON.stringify({
      decision: "ignored",
      reason: "capture-paused",
      host: originOf(url),
      attachment: false
    }));
    await rememberDownloadId(item.id);
    return;
  }
  if (!rules) rules = await getCaptureRules();
  else void getCaptureRules();
  const rulesWithoutExclusions = Object.assign({}, rules, {
    excludedSites: [],
    excludedAddresses: [],
    sessionBrowserSites: []
  });
  let capturable = isCapturableUrl(url, current.mime, current.filename, rules, attachment);
  if (!capturable && isOpaqueDownload(current)) {
    // Chrome fills filename/mime only after the response headers arrive. Give
    // an extensionless octet-stream a moment so Content-Disposition can decide.
    current = await settleOpaqueDownload(current);
    url = current.finalUrl || current.url || "";
    attachment = attachmentFor(url) || attachment;
    capturable = isCapturableUrl(url, current.mime, current.filename, rules, attachment);
  }
  if (!capturable && isDriveDownloadUrl(url)) {
    // Drive's /download endpoint is a file even when it answers with a generic
    // octet-stream and no filename. Keep the user's exclusions authoritative.
    try {
      capturable = !excludedFromCapture(new URL(url), rules);
    } catch (_) {
      capturable = false;
    }
  }
  if (!capturable) {
    let parsedForRule = null;
    try {
      const candidateUrl = new URL(url);
      if (candidateUrl.protocol === "http:" || candidateUrl.protocol === "https:") {
        parsedForRule = candidateUrl;
      }
    } catch (_) {}
    if (parsedForRule
        && excludedFromCapture(parsedForRule, rules)
        && isCapturableUrl(url, current.mime, current.filename, rulesWithoutExclusions, attachment)) {
      const excludedRawName = current.filename ? current.filename.split(/[\\/]/).pop() : "";
      void recordBrowserKeptDownload(current, excludedRawName, "site-rule");
    }
    console.info("[Gannet] download decision", JSON.stringify({
      decision: "ignored",
      reason: "not-capturable",
      host: originOf(url),
      attachment
    }));
    return;
  }

  const now = Date.now();
  for (const [key, until] of fallbackUntil) {
    if (until <= now) fallbackUntil.delete(key);
  }
  for (const [key, until] of fallbackTabs) {
    if (until <= now) fallbackTabs.delete(key);
  }
  if (fallbackUntil.has(url)) {
    fallbackUntil.delete(url);
    const fbRawName = current.filename ? current.filename.split(/[\\/]/).pop() : "";
    void recordBrowserKeptDownload(current, fbRawName, "force-browser");
    console.info("[Gannet] download decision", JSON.stringify({
      decision: "fallback-pass",
      reason: "fallback-marked-url",
      host: originOf(url),
      attachment
    }));
    await rememberDownloadId(item.id);
    return;
  }
  const tabId = Number.isInteger(current.tabId) ? current.tabId : item.tabId;
  if (tabId >= 0 && fallbackTabs.has(tabId)) {
    const fbRawName = current.filename ? current.filename.split(/[\\/]/).pop() : "";
    void recordBrowserKeptDownload(current, fbRawName, "force-browser");
    console.info("[Gannet] download decision", JSON.stringify({
      decision: "fallback-pass",
      reason: "fallback-marked-tab",
      host: originOf(url),
      attachment
    }));
    await rememberDownloadId(item.id);
    return;
  }
  // Mark before the host call: if Gannet is unavailable the browser keeps its
  // download, but a later worker start must not replay that same item.
  if (!markHandledNow(item.id)) {
    return;
  }
  const rawName = current.filename ? current.filename.split(/[\\/]/).pop() : downloadName(url);
  const name = sanitizeFileName(rawName);
  // Provisional cancel raced the host ack; on reject we restart the browser
  // download (best-effort: downloads.download cannot replay referrer/cookie
  // headers, so protected URLs may still fail in the browser - logged via the
  // handoff-failed decision line).
  downloadTakeovers.add(item.id);
  try {
    chrome.downloads.cancel(item.id, () => {
      if (chrome.runtime.lastError) downloadTakeovers.delete(item.id);
    });
  } catch (_) {}
  let reply;
  let failedReason = "";
  try {
    reply = await sendCapture({
      url,
      referrer: current.referrer || "",
      name,
      kind: captureKind(name, url, current.mime),
      browserStartedAt: current.startTime || item.startTime,
      browserDownloadId: item.id,
      fileSize: (current.fileSize && current.fileSize > 0) ? current.fileSize : (current.totalBytes || 0),
      mime: current.mime || ""
    }, tabId, "browser");
    if (!reply || !reply.ok) {
      failedReason = (reply && reply.error) ? String(reply.error).slice(0, 64) : "empty-reply";
    }
  } catch (err) {
    failedReason = "host-unreachable";
  }
  if (failedReason) {
    console.info("[Gannet] download decision", JSON.stringify({
      decision: "handoff-failed",
      reason: failedReason,
      host: originOf(url),
      attachment
    }));
    if (/^https?:/i.test(url)) fallbackUntil.set(url, Date.now() + FALLBACK_TTL_MS);
    if (Number.isInteger(tabId) && tabId >= 0) fallbackTabs.set(tabId, Date.now() + FALLBACK_TTL_MS);
    downloadTakeovers.delete(item.id);
    try { await chrome.downloads.download({ url, filename: name, conflictAction: "uniquify", saveAs: false }); } catch (_) {}
    void recordBrowserKeptDownload(item, name, "offline");
    return;
  }
  console.info("[Gannet] download decision", JSON.stringify({
    decision: "accepted",
    reason: attachment ? "attachment" : "type-match",
    host: originOf(url),
    attachment
  }));
}

chrome.downloads.onCreated.addListener((item) => { onBrowserDownload(item); });

if (typeof chrome !== "undefined" && chrome.downloads && chrome.downloads.onDeterminingFilename) {
  chrome.downloads.onDeterminingFilename.addListener((item, suggest) => {
    let suggested = false;
    const safeSuggest = (opts) => {
      if (suggested) return;
      suggested = true;
      try {
        if (opts && typeof opts.filename === "string" && opts.filename.trim()) {
          suggest(opts);
        } else {
          suggest();
        }
      } catch (_) {
        try { suggest(); } catch (_) {}
      }
    };

    try {
      if (!item || item.byExtensionId) {
        safeSuggest();
        return false;
      }

      // If already captured by Gannet onCreated or earlier:
      if (downloadTakeovers.has(item.id)) {
        safeSuggest();
        return false;
      }

      const rawUrl = item.finalUrl || item.url || "";

      // WhatsApp Web traffic exclusion (chunks)
      if (isWhatsAppTraffic(rawUrl, item.referrer)) {
        safeSuggest();
        return false;
      }

      // Telegram Web downloads (Service Worker / StreamSaver / blob)
      if (isTelegramDownload(item)) {
        const rawName = (item.filename ? item.filename.split(/[\\/]/).pop() : "").trim();
        const cleanName = sanitizeFileName(rawName || getBlobCleanName(item));
        if (cleanName && extensionFromName(cleanName)) {
          safeSuggest({ filename: cleanName, conflictAction: "uniquify" });
          return false;
        }
        safeSuggest();
        return false;
      }

      // 1. Data URL downloads (client-generated exports):
      if (typeof item.url === "string" && item.url.startsWith("data:")) {
        const cleanName = getBlobCleanName(item);
        if (cleanName && extensionFromName(cleanName)) {
          safeSuggest({ filename: cleanName, conflictAction: "uniquify" });
          return false;
        }
        safeSuggest();
        return false;
      }

      // 2. Blob downloads (e.g. WhatsApp Web, Telegram Web):
      if (rawUrl.startsWith("blob:")) {
        if (isCapturableBlob(item)) {
          const cleanName = getBlobCleanName(item);
          if (cleanName && extensionFromName(cleanName)) {
            safeSuggest({ filename: cleanName, conflictAction: "uniquify" });
            return false;
          }
        }
        safeSuggest();
        return false;
      }

      // 2. HTTP/HTTPS downloads on ANY website:
      if (/^https?:/i.test(rawUrl)) {
        (async () => {
          try {
            const paused = peekCapturePaused();
            if (paused === null ? await isCapturePaused() : paused) {
              safeSuggest();
              return;
            }
            let rules = peekCaptureRules();
            if (!rules) rules = await getCaptureRules();
            else void getCaptureRules();
            const checkCapturable = (targetUrl, mime, targetName, isAttachment) => {
              if (isCapturableUrl(targetUrl, mime, targetName, rules, isAttachment)) return true;
              if (!targetName) return false;
              const ext = extensionFromName(targetName);
              if (!ext || !rules.types.has(ext)) return false;
              try {
                return !excludedFromCapture(new URL(targetUrl), rules);
              } catch (_) {
                return false;
              }
            };
            let current = item;
            let url = rawUrl;
            let attachment = attachmentNoted(url) || attachmentNoted(current.url || "");
            let rawName = (current.filename ? current.filename.split(/[\\/]/).pop() : "").trim();
            let capturable = checkCapturable(url, current.mime, rawName, attachment);
            if (!capturable && isOpaqueDownload(current)) {
              current = await settleOpaqueDownload(current);
              url = current.finalUrl || current.url || rawUrl;
              attachment = attachmentNoted(url) || attachmentNoted(current.url || "") || attachment;
              rawName = (current.filename ? current.filename.split(/[\\/]/).pop() : "").trim();
              capturable = checkCapturable(url, current.mime, rawName, attachment);
            }
            if (!capturable && isDriveDownloadUrl(url)) {
              try {
                capturable = !excludedFromCapture(new URL(url), rules);
              } catch (_) {}
            }

            if (capturable) {
              const name = sanitizeFileName(rawName || downloadName(url));
              const reply = await sendCapture({
                url,
                referrer: current.referrer || "",
                name,
                kind: captureKind(name, url, current.mime || ""),
                browserStartedAt: current.startTime || item.startTime,
                browserDownloadId: item.id,
                fileSize: (current.fileSize && current.fileSize > 0) ? current.fileSize : (current.totalBytes || 0),
                mime: current.mime || ""
              }, Number.isInteger(current.tabId) ? current.tabId : item.tabId, "browser");

              if (reply && reply.ok) {
                downloadTakeovers.add(item.id);
                await rememberDownloadId(item.id);
                try {
                  chrome.downloads.cancel(item.id, () => {
                    void chrome.runtime.lastError;
                  });
                } catch (_) {}
                return;
              }
            }
          } catch (_) {}

          safeSuggest();
        })();
        return true;
      }
    } catch (_) {}

    safeSuggest();
    return false;
  });
}

const completedBlobCaptures = new Set();

chrome.downloads.onChanged.addListener((delta) => {
  if (!delta) return;

  // Staged blob/stream download completion (e.g. decrypted media from WhatsApp Web or Telegram Web).
  // Stateless lookup via chrome.downloads.search prevents MV3 service-worker
  // memory loss when worker sleeps during longer downloads.
  if (delta.state && delta.state.current === "complete") {
    if (completedBlobCaptures.has(delta.id)) return;
    chrome.downloads.search({ id: delta.id }).then(async (found) => {
      const item = found && found[0];
      const dataUrl = item && typeof item.url === "string" ? item.url : "";
      let captureData = false;
      if (dataUrl.startsWith("data:")) {
        const rules = await getCaptureRules();
        captureData = !(await isCapturePaused()) && isCapturableDataUrl(item, rules);
      }
      if (item && !item.byExtensionId && (isCapturableBlob(item) || isTelegramDownload(item) || captureData)) {
        if (completedBlobCaptures.has(delta.id)) return;
        completedBlobCaptures.add(delta.id);
        if (completedBlobCaptures.size > 200) {
          completedBlobCaptures.delete(completedBlobCaptures.keys().next().value);
        }
        const fullDiskPath = item.filename || "";
        const finalSize = (item.fileSize && item.fileSize > 0) ? item.fileSize : (item.totalBytes || 0);
        const rawName = (item.filename ? item.filename.split(/[\\/]/).pop() : "").trim();
        const cleanName = sanitizeFileName(rawName || getBlobCleanName(item));
        if (fullDiskPath) {
          const source = captureData
            ? "browser"
            : (isWhatsAppBlob(item) ? "whatsapp" : (isTelegramDownload(item) ? "telegram" : "browser"));
          const defaultRef = source === "whatsapp"
            ? "https://web.whatsapp.com/"
            : (source === "telegram" ? "https://web.telegram.org/" : "https://browser.download/");
          try {
            const reply = await sendStagedCapture({
              url: captureData ? "" : item.url,
              referrer: item.referrer || defaultRef,
              name: cleanName,
              stagedFilePath: fullDiskPath,
              fileSize: finalSize,
              mime: item.mime || "",
              source
            });
            if (reply && reply.ok) {
              try {
                chrome.downloads.erase({ id: delta.id }, () => {
                  void chrome.runtime.lastError;
                });
              } catch (_) {}
            }
          } catch (err) {
            console.warn("[Gannet] Failed to forward staged download to host", err);
          }
        }
      }
    }).catch((err) => {
      console.warn("[Gannet] Failed to search completed download item", err);
    });
  }

  if (!downloadTakeovers.has(delta.id)) return;
  if (!delta.state || delta.state.current !== "interrupted") return;
  downloadTakeovers.delete(delta.id);
  try {
    chrome.downloads.erase({ id: delta.id }, () => {
      const _ = chrome.runtime.lastError;
    });
  } catch (_) {}
});

// Media panel batch: the panel already validated and filtered the candidates;
// the embedding page becomes the Referer so hotlink-protected streams work.
function normalizeHttpUrl(value) {
  if (typeof value !== "string") return "";
  const trimmed = value.trim();
  if (!trimmed) return "";
  try {
    const parsed = new URL(trimmed);
    return parsed.protocol === "http:" || parsed.protocol === "https:" ? parsed.href : "";
  } catch (_) {
    return "";
  }
}

function normalizeItem(raw, pageUrl) {
  if (!raw || typeof raw.url !== "string") return null;
  let parsed;
  try {
    parsed = new URL(raw.url);
  } catch (_) {
    return null;
  }
  if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return null;
  const referrer = normalizeHttpUrl(raw.referrer) || normalizeHttpUrl(pageUrl);
  const stream = typeof raw.stream === "string" ? raw.stream.trim().toLowerCase() : "";
  const isDash = stream === "dash";
  const isYouTube = stream === "youtube";
  const isYtDl = stream === "ytdl";
  return {
    url: parsed.href,
    referrer,
    name: typeof raw.name === "string" ? raw.name : "",
    kind: typeof raw.kind === "string" ? raw.kind : "",
    stream: isDash || stream === "hls" || isYouTube || isYtDl ? stream : "",
    dashVideoId: (isDash || isYouTube || isYtDl) && typeof raw.dashVideoId === "string" ? raw.dashVideoId.trim() : "",
    dashAudioId: (isDash || stream === "hls") && typeof raw.dashAudioId === "string" ? raw.dashAudioId.trim() : "",
    dashTextId: isDash && typeof raw.dashTextId === "string" ? raw.dashTextId.trim() : ""
  };
}

async function onMediaBatch(sender, items, explicitTabId) {
  const senderUrl = sender && typeof sender.url === "string" && /^https?:\/\//i.test(sender.url) ? sender.url : "";
  const tabUrl = sender && sender.tab && typeof sender.tab.url === "string" ? sender.tab.url : "";
  const pageUrl = senderUrl || tabUrl || "";
  const normalized = (Array.isArray(items) ? items : [])
    .slice(0, 64)
    .map((item) => normalizeItem(item, pageUrl))
    .filter(Boolean);
  if (!normalized.length) return { ok: false, error: "no valid media urls" };

  const tgSwItems = normalized.filter((item) => isTelegramSwUrl(item.url));
  const directItems = normalized.filter((item) => !isTelegramSwUrl(item.url));

  let tgReply = null;
  if (tgSwItems.length) {
    const targetTabId = await resolveTelegramTabId(sender, explicitTabId);
    tgReply = await triggerTelegramStreamInTab(targetTabId, tgSwItems);
    if (!directItems.length) {
      return tgReply;
    }
  }

  const withAuth = await Promise.all(directItems.map(async (item) => {
    const auth = await captureAuth(item.url);
    return { ...item, userAgent: auth.userAgent, cookies: auth.cookies };
  }));
  try {
    // This path is only reached from the panel's explicit Download actions;
    // the flag tells the shell it may start the rows immediately. Any batch
    // without it is held paused by the shell.
    const payload = withAuth.map((item) => ({ ...item, autoStart: true, source: "panel" }));
    const directReply = await sendNativeCapture(captureEnvelope("BatchCaptureRequest", payload));
    if (tgReply && tgReply.ok && (!directReply || !directReply.ok)) {
      return tgReply;
    }
    return directReply;
  } catch (err) {
    return { ok: false, error: err && err.message ? err.message : String(err) };
  }
}

// DASH manifests live on the page's media origin and often require the page
// cookies/referrer. The content script cannot parse XML in the worker, so the
// worker fetches the text (host permissions bypass page CORS) and hands it back
// for DOMParser; no manifest data leaves the browser.
async function fetchDashManifest(url, referrer) {
  if (typeof url !== "string" || !/^https?:/i.test(url)) {
    return { ok: false, error: "invalid manifest url" };
  }
  const init = { credentials: "include", cache: "no-store" };
  if (typeof referrer === "string" && /^https?:/i.test(referrer)) init.referrer = referrer;
  try {
    let response;
    try {
      response = await fetch(url, init);
    } catch (err) {
      if (!init.referrer) throw err;
      delete init.referrer;
      response = await fetch(url, init);
    }
    if (!response.ok) return { ok: false, error: "manifest HTTP " + response.status };
    const MAX_MANIFEST_BYTES = 4 * 1024 * 1024;
    const rawLength = response.headers && typeof response.headers.get === "function"
      ? response.headers.get("content-length")
      : null;
    if (rawLength !== null && rawLength.trim() !== "") {
      const contentLength = Number(rawLength);
      if (Number.isFinite(contentLength) && contentLength > MAX_MANIFEST_BYTES) {
        return { ok: false, error: "manifest too large" };
      }
    }
    if (response.body && typeof response.body.getReader === "function" && typeof TextDecoder === "function" && typeof Uint8Array === "function") {
      const reader = response.body.getReader();
      const chunks = [];
      let totalBytes = 0;
      try {
        while (true) {
          const { done, value } = await reader.read();
          if (done) break;
          if (!value) continue;
          const chunk = value.buffer && typeof value.byteOffset === "number" && typeof value.byteLength === "number"
            ? new Uint8Array(value.buffer, value.byteOffset, value.byteLength)
            : new Uint8Array(value);
          totalBytes += chunk.byteLength;
          if (totalBytes > MAX_MANIFEST_BYTES) {
            try { await reader.cancel(); } catch (_) {}
            return { ok: false, error: "manifest too large" };
          }
          chunks.push(chunk);
        }
      } finally {
        try {
          if (typeof reader.releaseLock === "function") reader.releaseLock();
        } catch (_) {}
      }
      const merged = new Uint8Array(totalBytes);
      let offset = 0;
      for (const chunk of chunks) {
        merged.set(chunk, offset);
        offset += chunk.byteLength;
      }
      const text = new TextDecoder().decode(merged);
      return { ok: true, text };
    }
    const text = await response.text();
    if (text.length > MAX_MANIFEST_BYTES) return { ok: false, error: "manifest too large" };
    return { ok: true, text };
  } catch (err) {
    return { ok: false, error: err && err.message ? err.message : String(err) };
  }
}

async function probeHostStatus() {
  try {
    const reply = await Promise.race([
      chrome.runtime.sendNativeMessage("com.gannet.host", { type: "gannet-status" }),
      new Promise((resolve) => setTimeout(() => resolve(null), 1200))
    ]);
    return !!(reply && reply.ok && reply.connected === true);
  } catch (_) {
    return false;
  }
}

async function openDesktopApp() {
  try {
    const reply = await chrome.runtime.sendNativeMessage("com.gannet.host", { type: "gannet-show" });
    return {
      ok: !!(reply && reply.ok),
      connected: !!(reply && (reply.connected || reply.ok)),
      error: (reply && reply.error) || ""
    };
  } catch (err) {
    return { ok: false, connected: false, error: friendlyHostError(err) };
  }
}

async function sendHostSiteRule(host, rule) {
  let timer = null;
  try {
    return await Promise.race([
      Promise.resolve().then(() => chrome.runtime.sendNativeMessage("com.gannet.host", {
        type: "gannet-site-rule",
        site: host,
        rule
      })),
      new Promise((resolve) => {
        timer = setTimeout(() => resolve(null), SITE_RULE_TIMEOUT_MS);
      })
    ]);
  } catch (_) {
    return null;
  } finally {
    if (timer !== null) clearTimeout(timer);
  }
}

async function handleSiteRuleMessage(message) {
  const host = normalizeSiteHostname(message && message.site);
  const decision = typeof (message && message.decision) === "string" ? message.decision.trim() : "";
  if (!host || !SITE_RULE_DECISIONS.has(decision)) {
    return { ok: false, error: "ERR_INVALID_PAYLOAD" };
  }
  if (decision === "browser-until-restart") {
    await setSessionBrowserSite(host, true);
    return {
      ok: true,
      connected: true,
      mode: "browser-until-restart",
      blocked: false,
      sessionOverride: true
    };
  }
  const rule = decision === "always-browser" ? "block" : "allow";
  const reply = await sendHostSiteRule(host, rule);
  if (reply && reply.ok === true) {
    await setSessionBrowserSite(host, false);
    return {
      ok: true,
      connected: true,
      mode: decision,
      blocked: decision === "always-browser",
      sessionOverride: false
    };
  }
  if (reply && reply.error === "ERR_UNSUPPORTED_MESSAGE_TYPE") {
    return {
      ok: false,
      connected: true,
      mode: decision,
      unsupported: true,
      error: "ERR_UNSUPPORTED_MESSAGE_TYPE"
    };
  }
  if (reply) {
    return {
      ok: false,
      connected: reply.connected !== false,
      mode: decision,
      error: typeof reply.error === "string" && reply.error ? reply.error.slice(0, 64) : "ERR_SITE_RULE_FAILED"
    };
  }
  return {
    ok: false,
    connected: false,
    mode: decision,
    error: "Gannet desktop app is not running"
  };
}

function offlinePopupStatus() {
  return {
    ok: true,
    connected: false,
    totalSpeedBytesPerSec: null,
    activeCount: null,
    capabilities: null,
    legacyApp: false
  };
}

function sanitizeStatusCapabilities(raw) {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return null;
  const out = {};
  let count = 0;
  for (const [k, v] of Object.entries(raw)) {
    if (typeof v !== "boolean") continue;
    if (!/^[a-zA-Z0-9]{1,64}$/.test(k)) continue;
    out[k] = v;
    count++;
    if (count >= 32) break;
  }
  return out;
}

function normalizePopupStatus(reply) {
  if (!reply || typeof reply !== "object" || reply.ok === false || reply.connected !== true) {
    return offlinePopupStatus();
  }
  const totalSpeedBytesPerSec = Number.isInteger(reply.totalSpeedBytesPerSec) && reply.totalSpeedBytesPerSec >= 0
    ? reply.totalSpeedBytesPerSec
    : null;
  const activeCount = Number.isInteger(reply.activeCount) && reply.activeCount >= 0
    ? reply.activeCount
    : null;
  const capabilities = sanitizeStatusCapabilities(reply.capabilities);
  return {
    ok: true,
    connected: true,
    totalSpeedBytesPerSec,
    activeCount,
    capabilities,
    legacyApp: capabilities === null
  };
}

function sendPopupStatusToPort(port, status) {
  try {
    port.postMessage({ type: "gannet-status-update", status });
  } catch (_) {}
}

function broadcastPopupStatus(status) {
  lastPopupStatus = status;
  lastPopupStatusAt = Date.now();
  for (const port of popupPorts) {
    sendPopupStatusToPort(port, status);
  }
}

function clearPopupPollTimeout() {
  if (popupPollTimeout !== null) {
    clearTimeout(popupPollTimeout);
    popupPollTimeout = null;
  }
}

function stopPopupStatusPoller() {
  if (popupPollTimer !== null) {
    clearInterval(popupPollTimer);
    popupPollTimer = null;
  }
  clearPopupPollTimeout();
  popupPollPendingReqId = null;
  const port = popupNativePort;
  popupNativePort = null;
  if (port) {
    try { port.disconnect(); } catch (_) {}
  }
  lastPopupStatus = null;
  lastPopupStatusAt = 0;
}

function pollPopupStatusTick() {
  if (popupPorts.size === 0) return;
  if (popupPollPendingReqId !== null) return;
  if (typeof chrome === "undefined" || !chrome.runtime || typeof chrome.runtime.connectNative !== "function") {
    broadcastPopupStatus(offlinePopupStatus());
    return;
  }
  try {
    if (!popupNativePort) {
      const nativePort = chrome.runtime.connectNative("com.gannet.host");
      popupNativePort = nativePort;
      nativePort.onMessage.addListener((reply) => {
        if (popupPorts.size === 0 || popupNativePort !== nativePort) return;
        const hasReqId = reply && typeof reply.reqId === "string" && reply.reqId.length > 0;
        if (hasReqId && reply.reqId !== popupPollPendingReqId) return;
        clearPopupPollTimeout();
        popupPollPendingReqId = null;
        broadcastPopupStatus(normalizePopupStatus(reply));
      });
      nativePort.onDisconnect.addListener(() => {
        void chrome.runtime.lastError;
        if (popupNativePort !== nativePort) return;
        popupNativePort = null;
        clearPopupPollTimeout();
        popupPollPendingReqId = null;
        if (popupPorts.size > 0) {
          broadcastPopupStatus(offlinePopupStatus());
        }
      });
    }
    const reqId = String(++popupPollSeq);
    popupPollPendingReqId = reqId;
    clearPopupPollTimeout();
    popupPollTimeout = setTimeout(() => {
      popupPollTimeout = null;
      if (popupPollPendingReqId === reqId) {
        popupPollPendingReqId = null;
      }
    }, POPUP_POLL_TIMEOUT_MS);
    popupNativePort.postMessage({ type: "gannet-status", reqId });
  } catch (_) {
    clearPopupPollTimeout();
    popupPollPendingReqId = null;
    const brokenPort = popupNativePort;
    popupNativePort = null;
    if (brokenPort) {
      try { brokenPort.disconnect(); } catch (_) {}
    }
    if (popupPorts.size > 0) {
      broadcastPopupStatus(offlinePopupStatus());
    }
  }
}

function handlePopupPort(port) {
  popupPorts.add(port);
  port.onDisconnect.addListener(() => {
    void chrome.runtime.lastError;
    popupPorts.delete(port);
    if (popupPorts.size === 0) {
      stopPopupStatusPoller();
    }
  });
  if (lastPopupStatus) {
    sendPopupStatusToPort(port, lastPopupStatus);
  }
  if (popupPollTimer === null) {
    popupPollTimer = setInterval(pollPopupStatusTick, POPUP_POLL_INTERVAL_MS);
  }
  if (!lastPopupStatus && popupPollPendingReqId === null) {
    pollPopupStatusTick();
  }
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (!message) return;
  if (message.type === "gannet-popup-state") {
    const tabId = typeof message.tabId === "number" ? message.tabId : -1;
    const tabUrl = typeof message.url === "string" ? message.url : "";
    const manifestVersion = getManifestVersion();
    const useCachedStatus = lastPopupStatus && (Date.now() - lastPopupStatusAt < POPUP_STATUS_CACHE_MS);
    Promise.all([
      useCachedStatus ? Promise.resolve(lastPopupStatus.connected === true) : probeHostStatus(),
      isCapturePaused(),
      getCaptureRules(),
      hasOptionalPermission("cookies")
    ]).then(([connected, paused, rules, hasCookiesPermission]) => {
      sendResponse({
        ok: true,
        connected,
        paused,
        version: manifestVersion,
        streams: getStreamsForTab(tabId, tabUrl),
        mediaPanelMinSizeMb: rules.mediaPanelMinSizeMb,
        mediaPanelAllowTs: rules.mediaPanelAllowTs,
        excludedSites: rules.excludedSites.slice(),
        sessionBrowserSites: (rules.sessionBrowserSites || []).slice(),
        hasCookiesPermission
      });
    }).catch(() => sendResponse({ ok: false, connected: false, paused: capturePausedState === true, streams: [] }));
    return true;
  }
  if (message.type === "gannet-browser-kept") {
    readBrowserKeptDownloads()
      .then((items) => sendResponse({ ok: true, items: Array.isArray(items) ? items : [] }))
      .catch(() => sendResponse({ ok: true, items: [] }));
    return true;
  }
  if (message.type === "gannet-site-rule") {
    handleSiteRuleMessage(message)
      .then(sendResponse)
      .catch(() => sendResponse({ ok: false, error: "ERR_SITE_RULE_FAILED" }));
    return true;
  }
  if (message.type === "gannet-set-paused") {
    setCapturePaused(message.paused === true)
      .then((paused) => sendResponse({ ok: true, paused }))
      .catch(() => sendResponse({ ok: false }));
    return true;
  }
  if (message.type === "gannet-show-app") {
    openDesktopApp()
      .then(sendResponse)
      .catch((err) => sendResponse({ ok: false, connected: false, error: friendlyHostError(err) }));
    return true;
  }
  if (message.type === "gannet-capture-tab") {
    const url = typeof message.url === "string" ? message.url : "";
    const tabId = typeof message.tabId === "number" ? message.tabId : -1;
    const title = typeof message.title === "string" ? message.title : "";
    if (!/^https?:/i.test(url)) {
      sendResponse({ ok: false, error: "Only http/https pages can be sent to Gannet." });
      return false;
    }
    onCapture(tabId, url, url, "action", title)
      .then((reply) => sendResponse(reply || { ok: false, error: "empty host reply" }))
      .catch((err) => sendResponse({ ok: false, error: err && err.message ? err.message : String(err) }));
    return true;
  }
  if (message.type === "gannet-request-auth-permission") {
    requestAuthCapturePermission()
      .then((granted) => sendResponse({ ok: true, granted: !!granted }))
      .catch(() => sendResponse({ ok: false, granted: false }));
    return true;
  }
  if (message.type === "gannet-refresh-config") {
    if (captureRules) captureRules.fetchedAt = 0;
    captureRulesRetryAt = 0;
    Promise.all([getCaptureRules(), isCapturePaused()])
      .then(([rules, paused]) => sendResponse(captureRulesReply(rules, paused)))
      .catch(() => sendResponse({ ok: false, error: "config unavailable" }));
    return true;
  }
  if (message.type === "gannet-streams") {
    const tabId = sender.tab && sender.tab.id;
    const tabUrl = (sender.tab && sender.tab.url) || sender.url || "";
    const items = getStreamsForTab(tabId, tabUrl);
    // The panel needs the policy on every refresh so a settings change lands
    // without a page reload; getCaptureRules keeps the existing 60 s TTL.
    getCaptureRules()
      .then((rules) => sendResponse({
        items,
        mediaPanelMinSizeMb: rules.mediaPanelMinSizeMb,
        mediaPanelAllowTs: rules.mediaPanelAllowTs
      }))
      .catch(() => sendResponse({
        items,
        mediaPanelMinSizeMb: DEFAULT_MEDIA_MIN_SIZE_MB,
        mediaPanelAllowTs: false
      }));
    return true;
  }
  if (message.type === "gannet-streams-clear") {
    const tabId = (sender.tab && typeof sender.tab.id === "number")
      ? sender.tab.id
      : (typeof message.tabId === "number" ? message.tabId : -1);
    if (tabId >= 0) {
      streamsByTab.delete(tabId);
      persistStreams();
      refreshBadge(tabId);
    }
    sendResponse({ ok: true });
    return false;
  }
  if (message.type === "gannet-dash-manifest" || message.type === "gannet-hls-manifest" || message.type === "gannet-manifest-text") {
    fetchDashManifest(message.url, message.referrer)
      .then(sendResponse)
      .catch((err) => sendResponse({ ok: false, error: friendlyHostError(err) }));
    return true; // async response
  }
  if (message.type === "gannet-measure-media") {
    measureMedia(message, sender)
      .then(sendResponse)
      .catch(() => sendResponse({ ok: false, error: "measure failed" }));
    return true; // async response
  }
  if (message.type === "gannet-config-request") {
    Promise.all([getCaptureRules(), isCapturePaused()])
      .then(([rules, paused]) => sendResponse(captureRulesReply(rules, paused)))
      .catch(() => sendResponse({ ok: false, error: "config unavailable" }));
    return true; // async response
  }
  if (message.type === "gannet-takeover") {
    const url = typeof message.url === "string" ? message.url : "";
    if (!/^https?:/i.test(url)) {
      sendResponse({ ok: false, ignored: true, error: "not capturable" });
      return false;
    }
    const referrer = message.referrer || (sender.tab && sender.tab.url) || "";
    const forced = message.forced === true;
    const isMegaShare = /^https?:\/\/(?:www\.)?mega\.(?:nz|co\.nz|io)\/(?:file|folder|embed)\//i.test(url)
      || /^https?:\/\/(?:www\.)?mega\.(?:nz|co\.nz|io)\/#F?!/i.test(url);
    const name = typeof message.name === "string" && message.name
      ? sanitizeFileName(message.name)
      : (isMegaShare ? "" : downloadName(url));
    getCaptureRules().then((rules) => {
      if (!forced && !isCapturableUrl(url, "", name, rules)) {
        // The page listener already cancelled the click; it will navigate so
        // the browser can handle this excluded type/site normally.
        sendResponse({ ok: false, ignored: true, error: "filtered" });
        return;
      }
      if (isTelegramSwUrl(url)) {
        const targetTabId = sender && sender.tab && typeof sender.tab.id === "number" ? sender.tab.id : -1;
        return triggerTelegramStreamInTab(targetTabId, [{ url, name }]).then(sendResponse).catch((err) => {
          sendResponse({ ok: false, error: err && err.message ? err.message : String(err) });
        });
      }
      return sendCapture({
        url,
        referrer,
        name,
        kind: captureKind(name, url, "")
      }, sender.tab && sender.tab.id, "link").then(sendResponse).catch((err) => {
        sendResponse({ ok: false, error: err && err.message ? err.message : String(err) });
      });
    }).catch(() => sendResponse({ ok: false, error: "config unavailable" }));
    return true; // async response
  }
  if (message.type === "gannet-fallback") {
    const url = typeof message.url === "string" ? message.url : "";
    const until = Date.now() + FALLBACK_TTL_MS;
    if (/^https?:/i.test(url)) fallbackUntil.set(url, until);
    if (sender.tab && sender.tab.id >= 0) fallbackTabs.set(sender.tab.id, until);
    sendResponse({ ok: true });
    return false;
  }
  if (message.type !== "gannet-media") return;
  onMediaBatch(sender, message.items, message.tabId).then(sendResponse);
  return true; // async response
});

function base64ToUint8(b64) {
  if (!b64) return new Uint8Array(0);
  const bin = atob(b64);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) {
    bytes[i] = bin.charCodeAt(i);
  }
  return bytes;
}

let bridgeNativePort = null;
const bridgePending = new Map();
let bridgeSeq = 0;

function resetBridgeNativePort(reason) {
  bridgeNativePort = null;
  for (const [, resolve] of bridgePending) {
    try { resolve({ ok: false, error: reason || "native port disconnected" }); } catch (_) {}
  }
  bridgePending.clear();
}

function sendBridgeNative(payload) {
  if (typeof chrome === "undefined" || !chrome.runtime || typeof chrome.runtime.connectNative !== "function") {
    return null;
  }
  return new Promise((resolve) => {
    try {
      if (!bridgeNativePort) {
        bridgeNativePort = chrome.runtime.connectNative("com.gannet.host");
        bridgeNativePort.onMessage.addListener((reply) => {
          const reqId = reply && typeof reply.reqId === "string" ? reply.reqId : "";
          if (!reqId) return;
          const fn = bridgePending.get(reqId);
          if (fn) {
            bridgePending.delete(reqId);
            fn(reply);
          }
        });
        bridgeNativePort.onDisconnect.addListener(() => {
          const err = chrome.runtime.lastError ? chrome.runtime.lastError.message : "native port closed";
          resetBridgeNativePort(err);
        });
      }
      const reqId = "nb_" + (++bridgeSeq) + "_" + Date.now();
      bridgePending.set(reqId, resolve);
      bridgeNativePort.postMessage({ ...payload, reqId });
    } catch (err) {
      resetBridgeNativePort(err && err.message ? err.message : String(err));
      resolve({ ok: false, error: err && err.message ? err.message : String(err) });
    }
  });
}

async function cancelBridgeSession(session) {
  if (!session || !session.cancelUrl || !session.token) return;
  try {
    const viaNative = sendBridgeNative({
      type: "gannet-stream-cancel",
      cancelUrl: session.cancelUrl,
      token: session.token
    });
    if (viaNative) {
      await viaNative;
      return;
    }
    await fetch(session.cancelUrl, {
      method: "POST",
      headers: { "X-Gannet-Stream-Token": session.token }
    });
  } catch (_) {}
}

function handleStreamPort(port) {
  const sessions = new Map();

  function safePost(msg) {
    try { port.postMessage(msg); } catch (_) {}
  }

  port.onMessage.addListener(async (msg) => {
    if (!msg || typeof msg.id !== "string") return;
    const id = msg.id;

    if (msg.action === "open") {
      try {
        const url = typeof msg.url === "string" ? msg.url : "";
        const ref = typeof msg.referrer === "string" ? msg.referrer : "";
        const isTg = urlHostMatches(url, "telegram.org")
          || urlHostMatches(url, "telesco.pe")
          || urlHostMatches(ref, "telegram.org")
          || urlHostMatches(ref, "telesco.pe");
        const cleanName = sanitizeFileName(msg.name || downloadName(url));
        const openReq = {
          type: "gannet-stream-open",
          url,
          name: cleanName,
          fileSize: typeof msg.fileSize === "number" && msg.fileSize > 0 ? msg.fileSize : 0,
          mime: typeof msg.mime === "string" ? msg.mime : "",
          referrer: ref,
          source: isTg ? "telegram" : "browser",
          userAgent: typeof navigator !== "undefined" && navigator.userAgent ? navigator.userAgent : ""
        };
        const viaNative = sendBridgeNative(openReq);
        const reply = viaNative
          ? await viaNative
          : await chrome.runtime.sendNativeMessage("com.gannet.host", openReq);

        if (reply && reply.ok && reply.pushUrl && reply.token) {
          sessions.set(id, {
            pushUrl: reply.pushUrl,
            finishUrl: reply.finishUrl,
            cancelUrl: reply.cancelUrl,
            token: reply.token,
            cancelled: false,
            finished: false,
            queue: Promise.resolve()
          });
          safePost({ action: "opened", id, ok: true });
        } else {
          safePost({ action: "opened", id, ok: false });
        }
      } catch (_) {
        safePost({ action: "opened", id, ok: false });
      }
      return;
    }

    const session = sessions.get(id);
    if (!session) {
      if (msg.action === "chunk") safePost({ action: "ack", id, ok: false });
      return;
    }

    if (msg.action === "chunk") {
      session.queue = session.queue.then(async () => {
        if (session.cancelled || session.finished) {
          safePost({ action: "ack", id, ok: false });
          return;
        }
        try {
          const viaNative = sendBridgeNative({
            type: "gannet-stream-chunk",
            pushUrl: session.pushUrl,
            token: session.token,
            b64: typeof msg.b64 === "string" ? msg.b64 : ""
          });
          let ok = false;
          if (viaNative) {
            const reply = await viaNative;
            ok = !!(reply && reply.ok);
          } else {
            const bytes = base64ToUint8(msg.b64);
            const res = await fetch(session.pushUrl, {
              method: "POST",
              headers: {
                "Content-Type": "application/octet-stream",
                "X-Gannet-Stream-Token": session.token
              },
              body: bytes
            });
            ok = res.ok;
          }
          if (!ok) {
            session.cancelled = true;
            await cancelBridgeSession(session);
            safePost({ action: "ack", id, ok: false });
          } else {
            safePost({ action: "ack", id, ok: true });
          }
        } catch (_) {
          session.cancelled = true;
          await cancelBridgeSession(session);
          safePost({ action: "ack", id, ok: false });
        }
      });
      return;
    }

    if (msg.action === "finish") {
      session.queue = session.queue.then(async () => {
        if (session.cancelled || session.finished) {
          sessions.delete(id);
          return;
        }
        session.finished = true;
        try {
          const viaNative = sendBridgeNative({
            type: "gannet-stream-finish",
            finishUrl: session.finishUrl,
            token: session.token,
            error: msg.error || ""
          });
          if (viaNative) {
            await viaNative;
          } else {
            await fetch(session.finishUrl, {
              method: "POST",
              headers: {
                "Content-Type": "application/json",
                "X-Gannet-Stream-Token": session.token
              },
              body: JSON.stringify({ error: msg.error || null })
            });
          }
        } catch (_) {}
        sessions.delete(id);
      });
    }
  });

  port.onDisconnect.addListener(() => {
    void chrome.runtime.lastError;
    for (const [, session] of sessions) {
      if (!session.finished && !session.cancelled && session.cancelUrl) {
        session.cancelled = true;
        void cancelBridgeSession(session);
      }
    }
    sessions.clear();
  });
}

if (typeof chrome !== "undefined" && chrome.runtime && chrome.runtime.onConnect) {
  chrome.runtime.onConnect.addListener((port) => {
    if (!port) return;
    if (port.name === "gannet-popup") {
      handlePopupPort(port);
      return;
    }
    if (port.name === "gannet-stream-port") {
      handleStreamPort(port);
    }
  });
}
