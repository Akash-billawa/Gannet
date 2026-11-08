// ReaDM connector (MV3 service worker) - adds a context-menu entry on links,
// a toolbar action for the current page, and the media-panel bridge. All
// captures travel to the ReaDM native messaging host, which hands them to the
// running ReaDM shell over its ReaDM.Capture pipe.
//
// Stream detection: the panel cannot see MSE traffic from page JS, so the
// worker observes HLS/DASH manifests per tab (URL shape) and by response
// content-type (extensionless manifests). Requests issued from a service
// worker carry tabId -1, so those are bucketed by initiator origin instead.
// Main-frame navigation resets the tab's list and its origin bucket.
const streamsByTab = new Map();
const streamsByOrigin = new Map();
const STREAM_CAP = 32;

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

const VIDEO_EXT = /\.(mp4|webm|mkv|mov|m4v|avi|flv|wmv|ts|ogv)(?:$|[?#/&=])/i;
const AUDIO_EXT = /\.(mp3|m4a|aac|opus|ogg|oga|wav|flac|wma)(?:$|[?#/&=])/i;
const SUB_EXT = /\.(srt|vtt|sub|ass|ttml|dfxp|lrc)(?:$|[?#/&=])/i;
const DOC_EXT = /\.(pdf|doc|docx|xls|xlsx|ppt|pptx|txt|epub)(?:$|[?#/&=])/i;
const ARCHIVE_EXT = /\.(zip|rar|7z|tar|gz|bz2|xz|iso)(?:$|[?#/&=])/i;
const PROGRAM_EXT = /\.(exe|msi|msix|appx|apk|dmg|pkg|deb|rpm)(?:$|[?#/&=])/i;

// Automatic takeover types. The user can edit this list in Options -> File
// types; the shell writes the policy to settings.json and the native host
// serves it through the readm-config message.
const DEFAULT_CAPTURE_TYPES = [
  "mp4", "webm", "mkv", "mov", "m4v", "avi", "flv", "wmv", "ts", "ogv",
  "mp3", "m4a", "aac", "opus", "ogg", "oga", "wav", "flac", "wma",
  "srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc",
  "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "mobi", "azw3",
  "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "iso",
  "exe", "msi", "msix", "appx", "apk", "dmg", "pkg", "deb", "rpm", "torrent"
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
  "audio/x-ms-wma": "wma"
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
// noted here are handed to ReaDM as capturable downloads regardless of file
// type. Query strings are never kept in the cache key beyond what we already
// have in memory (we store the full url for lookup) - diagnostics redact it.
const attachmentUrlCache = new Map();
const ATTACHMENT_CACHE_CAP = 256;
const ATTACHMENT_CACHE_TTL_MS = 2 * 60 * 1000;
function noteAttachment(url) {
  if (typeof url !== "string" || !/^https?:/i.test(url)) return;
  const now = Date.now();
  attachmentUrlCache.set(url, now);
  try { console.info("[ReaDM] attachment noted", redactUrlForLog(url)); } catch (_) {}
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

function downloadName(rawUrl) {
  try {
    const base = decodeURIComponent(new URL(rawUrl).pathname.split("/").pop() || "");
    return base || "download";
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
// Six 250 ms polls cover the normal header-parsing window without stalling a
// large download (the browser copy continues during the wait).
async function settleOpaqueDownload(item) {
  let current = item;
  for (let attempt = 0; attempt < 6; attempt++) {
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

function defaultCaptureRules() {
  return {
    types: new Set(DEFAULT_CAPTURE_TYPES),
    excludedSites: [],
    excludedAddresses: [],
    mediaPanelMinSizeMb: DEFAULT_MEDIA_MIN_SIZE_MB,
    mediaPanelAllowTs: true,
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
    mediaPanelMinSizeMb: normalizeMediaMinSizeMb(source.mediaPanelMinSizeMb),
    mediaPanelAllowTs: normalizeMediaAllowTs(source.mediaPanelAllowTs),
    ...resolveSpecialKeys(
      source.forceKey == null ? DEFAULT_FORCE_KEY : source.forceKey,
      source.preventKey == null ? DEFAULT_PREVENT_KEY : source.preventKey),
    fetchedAt: Number(source.fetchedAt) || 0
  };
}

async function ensureCaptureRules() {
  if (captureRules) return captureRules;
  if (!captureRulesLoad) {
    captureRulesLoad = (async () => {
      let stored = null;
      try {
        const data = await chrome.storage.local.get(CAPTURE_RULES_KEY);
        stored = data && data[CAPTURE_RULES_KEY];
      } catch (_) {
        // Storage may be unavailable in a restricted profile; defaults still work.
      }
      captureRules = normalizeCaptureRules(stored);
      return captureRules;
    })();
  }
  return captureRulesLoad;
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
        chrome.runtime.sendNativeMessage("com.readm.host", { type: "readm-config" }),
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

function captureRulesReply(rules) {
  return {
    ok: true,
    fileTypes: Array.from(rules.types),
    excludedSites: rules.excludedSites.slice(),
    excludedAddresses: rules.excludedAddresses.slice(),
    mediaPanelMinSizeMb: rules.mediaPanelMinSizeMb,
    mediaPanelAllowTs: rules.mediaPanelAllowTs,
    forceCaptureKey: rules.forceKey,
    preventCaptureKey: rules.preventKey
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
  return normalizeCaptureType(value.slice(dot + 1));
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

    const clean = cleanMediaUrl(url);
    const cu = new URL(clean);
    return `${stream || "prog"}:${cu.origin}${cu.pathname}`;
  } catch (_) {
    return url;
  }
}

function streamName(url) {
  try {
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
// authenticated download can survive the handoff to ReaDM. Never send a whole
// profile jar: scope, count, field sizes, and total bytes are all bounded.
async function captureAuth(url) {
  const cacheKey = String(url || "");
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
    if (VIDEO_EXT.test(probe) || probe.includes("videoplayback")) return "video";
    if (AUDIO_EXT.test(probe)) return "music";
    if (SUB_EXT.test(probe)) return "sub";
    if (DOC_EXT.test(probe)) return "doc";
    if (ARCHIVE_EXT.test(probe)) return "archive";
    if (PROGRAM_EXT.test(probe)) return "file";
  } catch (_) { /* not a media URL */ }
  return "";
}

function recordStream(key, store, item) {
  if (!item || !item.url) return;
  const list = store.get(key) || [];
  const targetKey = mediaKey(item.url, item.stream);
  const existing = list.find((entry) => mediaKey(entry.url, entry.stream) === targetKey);
  if (existing) {
    if (item.size && item.size > (existing.size || 0)) {
      existing.size = item.size;
    }
    existing.url = cleanMediaUrl(item.url);
    persistStreams();
    return;
  }
  list.push({
    ...item,
    url: cleanMediaUrl(item.url),
    key: targetKey
  });
  store.set(key, list.slice(-STREAM_CAP));
  persistStreams();
  console.info("[ReaDM] capture", item.kind, item.stream || "progressive", targetKey);
}

function refreshBadge(tabId) {
  if (tabId < 0) return;
  const count = (streamsByTab.get(tabId) || []).length;
  chrome.action.setBadgeText({ tabId, text: count ? String(count) : "" }).catch(() => {});
  chrome.action.setBadgeBackgroundColor({ color: "#0f766e" }).catch(() => {});
}

function record(details, item) {
  if (!item || !item.url) return;
  if (details.tabId >= 0) {
    recordStream(details.tabId, streamsByTab, item);
    refreshBadge(details.tabId);
    return;
  }
  const origin = originOf(details.initiator || details.documentUrl || details.url);
  if (origin) recordStream(origin, streamsByOrigin, item);
}

function observeStream(details) {
  if (details.type === "main_frame") {
    if (details.tabId >= 0) {
      streamsByTab.delete(details.tabId);
      persistStreams();
      refreshBadge(details.tabId);
    }
    return;
  }
  const url = details.url;
  const kind = streamKind(url);
  if (kind) {
    const isStream = kind === "dash" || kind === "hls";
    const targetUrl = isStream ? url : cleanMediaUrl(url);
    let size = 0;
    const clenMatch = url.match(/[?&/]clen[=/](\d+)/);
    if (clenMatch) size = parseInt(clenMatch[1], 10) || 0;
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

  const url = details.url;
  if (isMediaFragment(url.toLowerCase())) return;
  let stream = "";
  let kind = "";

  if (contentType.includes("mpegurl") || contentType.includes("vnd.apple") || /\.m3u8(?:$|[?#/&=])/i.test(url)) {
    stream = "hls";
    kind = "stream";
  } else if (contentType.includes("dash+xml") || contentType.includes("dash.mpd") || contentType.includes("application/dash") || /\.mpd(?:$|[?#/&=])/i.test(url)) {
    stream = "dash";
    kind = "stream";
  } else if (contentType.startsWith("video/") || VIDEO_EXT.test(url) || url.includes("videoplayback") || (url.includes("cdninstagram.com") && url.includes("/v/")) || (url.includes("fbcdn.net") && url.includes("/v/"))) {
    // Progressive video (e.g. Instagram Reels, Facebook, MP4s, direct video)
    if (size > 0 && size < 50_000) return; // filter tiny icons / trackers
    stream = "";
    kind = "video";
  } else if (contentType.startsWith("audio/") || AUDIO_EXT.test(url)) {
    if (size > 0 && size < 20_000) return;
    stream = "";
    kind = "music";
  } else if (contentType.includes("vtt") || contentType.includes("subrip") || contentType.includes("ttml") || SUB_EXT.test(url)) {
    stream = "";
    kind = "sub";
  } else if (contentType.includes("pdf") || DOC_EXT.test(url)) {
    stream = "";
    kind = "doc";
  } else if (contentType.includes("zip") || contentType.includes("compressed") || ARCHIVE_EXT.test(url)) {
    stream = "";
    kind = "archive";
  } else if (PROGRAM_EXT.test(url) || getHeader("content-disposition").toLowerCase().includes("attachment")) {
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
// ReaDM. Deliberately a separate listener: the media classifier does not
// cover the download case and must not grow one either.
chrome.webRequest.onHeadersReceived.addListener((details) => {
  if (!details || typeof details.url !== "string") return;
  const headers = Array.isArray(details.responseHeaders) ? details.responseHeaders : [];
  for (const h of headers) {
    if (h && /content-disposition/i.test(String(h.name || "")) && /attachment/i.test(String(h.value || ""))) {
      noteAttachment(details.url);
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

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.removeAll(() => {
    chrome.contextMenus.create({
      id: "readm-download-link",
      title: "Download with ReaDM",
      contexts: ["link"]
    });
  });
});

// Dev diagnostics: report outcome to debug console without mutating real tab titles
async function report(tabId, outcome) {
  console.debug("[ReaDM background]", { tabId, outcome });
}

async function sendCapture(item, tabId, source) {
  const auth = await captureAuth(item.url);
  const payload = {
    url: item.url,
    referrer: item.referrer || "",
    name: item.name || downloadName(item.url),
    kind: item.kind || downloadKind(item.url, ""),
    userAgent: auth.userAgent,
    cookies: auth.cookies
  };
  // 0.5.4 intake label: the shell only buffering-gates unlabelled captures,
  // so an explicit action/link never waits and a browser takeover can be
  // checked against its real DownloadItem startTime.
  if (source) payload.source = source;
  if (item.browserStartedAt) payload.browserStartedAt = item.browserStartedAt;
  if (Number.isInteger(item.browserDownloadId)) payload.browserDownloadId = item.browserDownloadId;
  const reply = await chrome.runtime.sendNativeMessage("com.readm.host", payload);
  return reply || { ok: false, error: "empty host reply" };
}

async function onCapture(tabId, url, referrer, source) {
  // Explicit action/link menus may send any http(s) URL; the host rejects
  // non-absolute values, so this path does not apply the automatic filter.
  if (!url) return { ok: false, error: "no url" };
  try {
    const reply = await sendCapture({ url, referrer: referrer || "", name: downloadName(url), kind: downloadKind(url, "") }, tabId, source || "link");
    await report(tabId, "sent " + !!reply.ok);
    return reply;
  } catch (err) {
    const message = err && err.message ? err.message : String(err);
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
      const raw = await chrome.runtime.sendNativeMessage("com.readm.host", {
        type: "readm-measure",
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
  if (info.menuItemId !== "readm-download-link" || !info.linkUrl) return;
  onCapture(info.tabId, info.linkUrl, info.frameUrl || info.pageUrl || "", "link");
});

// Browser-native download start (Content-Disposition / download attribute or a
// missed link click). Hand it to ReaDM first; only cancel the browser copy once
// the native host acknowledges. If ReaDM is down the browser download survives.
async function onBrowserDownload(item) {
  if (!item || typeof item.id !== "number" || item.byExtensionId) return;
  // Wait for the browser-session seed so replayed historical items are known
  // before the first one is examined. The promise resolves immediately when
  // this browser session was already seeded.
  await handledDownloadSeed;
  const seen = await loadHandledDownloadIds();
  if (seen.has(item.id)) return;
  // Historical items must be remembered even when they are filtered out, so a
  // later worker start never re-examines them.
  if (item.state !== "in_progress") {
    await rememberDownloadId(item.id);
    return;
  }
  const startedAt = Date.parse(item.startTime);
  if (!Number.isFinite(startedAt) || Date.now() - startedAt > 60000) {
    console.info("[ReaDM] download decision", JSON.stringify({
      decision: "ignored",
      reason: "stale",
      host: originOf(item.finalUrl || item.url || ""),
      attachment: attachmentNoted(item.finalUrl || "") || attachmentNoted(item.url || "")
    }));
    await rememberDownloadId(item.id);
    return;
  }

  let current = item;
  let url = current.finalUrl || current.url || "";
  const rules = await getCaptureRules();
  const attachmentFor = (u) => attachmentNoted(u);
  let attachment = attachmentFor(url) || attachmentFor(current.finalUrl || "");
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
    console.info("[ReaDM] download decision", JSON.stringify({
      decision: "ignored",
      reason: "not-capturable",
      host: originOf(url),
      attachment
    }));
    await rememberDownloadId(item.id);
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
    console.info("[ReaDM] download decision", JSON.stringify({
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
    console.info("[ReaDM] download decision", JSON.stringify({
      decision: "fallback-pass",
      reason: "fallback-marked-tab",
      host: originOf(url),
      attachment
    }));
    await rememberDownloadId(item.id);
    return;
  }
  // Mark before the host call: if ReaDM is unavailable the browser keeps its
  // download, but a later worker start must not replay that same item.
  if (!(await rememberDownloadId(item.id))) {
    return;
  }
  const name = current.filename ? current.filename.split(/[\\/]/).pop() : downloadName(url);
  let reply;
  try {
    reply = await sendCapture({
      url,
      referrer: current.referrer || "",
      name,
      kind: captureKind(name, url, current.mime),
      browserStartedAt: current.startTime || item.startTime,
      browserDownloadId: item.id
    }, tabId, "browser");
  } catch (err) {
    console.info("[ReaDM] download decision", JSON.stringify({
      decision: "handoff-failed",
      reason: "host-unreachable",
      host: originOf(url),
      attachment
    }));
    return;
  }
  if (!reply || !reply.ok) {
    console.info("[ReaDM] download decision", JSON.stringify({
      decision: "handoff-failed",
      reason: (reply && reply.error) ? String(reply.error).slice(0, 64) : "empty-reply",
      host: originOf(url),
      attachment
    }));
    return;
  }
  console.info("[ReaDM] download decision", JSON.stringify({
    decision: "accepted",
    reason: attachment ? "attachment" : "type-match",
    host: originOf(url),
    attachment
  }));
  downloadTakeovers.add(item.id);
  try {
    await chrome.downloads.cancel(item.id);
  } catch (_) {
    downloadTakeovers.delete(item.id);
  }
}

chrome.downloads.onCreated.addListener((item) => { onBrowserDownload(item); });

chrome.downloads.onChanged.addListener((delta) => {
  if (!delta || !downloadTakeovers.has(delta.id)) return;
  if (!delta.state || delta.state.current !== "interrupted") return;
  downloadTakeovers.delete(delta.id);
  chrome.downloads.erase({ id: delta.id }).catch(() => {});
});

// Media panel batch: the panel already validated and filtered the candidates;
// the embedding page becomes the Referer so hotlink-protected streams work.
function normalizeItem(raw, pageUrl) {
  if (!raw || typeof raw.url !== "string") return null;
  let parsed;
  try {
    parsed = new URL(raw.url);
  } catch (_) {
    return null;
  }
  if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return null;
  const referrer = typeof raw.referrer === "string" && raw.referrer ? raw.referrer : pageUrl || "";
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

async function onMediaBatch(sender, items) {
  const pageUrl = (sender && sender.tab && sender.tab.url) || (sender && sender.url) || "";
  const normalized = (Array.isArray(items) ? items : [])
    .slice(0, 64)
    .map((item) => normalizeItem(item, pageUrl))
    .filter(Boolean);
  if (!normalized.length) return { ok: false, error: "no valid media urls" };
  const withAuth = await Promise.all(normalized.map(async (item) => {
    const auth = await captureAuth(item.url);
    return { ...item, userAgent: auth.userAgent, cookies: auth.cookies };
  }));
  try {
    // This path is only reached from the panel's explicit Download actions;
    // the flag tells the shell it may start the rows immediately. Any batch
    // without it is held paused by the shell.
    const reply = await chrome.runtime.sendNativeMessage("com.readm.host", { items: withAuth, autoStart: true, source: "panel" });
    return reply || { ok: false, error: "empty host reply" };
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
    const text = await response.text();
    if (text.length > 4 * 1024 * 1024) return { ok: false, error: "manifest too large" };
    return { ok: true, text };
  } catch (err) {
    return { ok: false, error: err && err.message ? err.message : String(err) };
  }
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (!message) return;
  if (message.type === "readm-streams") {
    const tabId = sender.tab && sender.tab.id;
    const origin = originOf((sender.tab && sender.tab.url) || sender.url || "");
    const items = [];
    const seen = new Set();
    const tabStreams = (typeof tabId === "number" && tabId >= 0 ? streamsByTab.get(tabId) : null) || [];
    const pool = tabStreams.length > 0 ? tabStreams : (origin ? streamsByOrigin.get(origin) || [] : []);
    for (const item of pool) {
      if (seen.has(item.url)) continue;
      seen.add(item.url);
      items.push(item);
    }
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
        mediaPanelAllowTs: true
      }));
    return true;
  }
  if (message.type === "readm-streams-clear") {
    const tabId = sender.tab && sender.tab.id;
    if (typeof tabId === "number" && tabId >= 0) {
      streamsByTab.delete(tabId);
      persistStreams();
      refreshBadge(tabId);
    }
    sendResponse({ ok: true });
    return false;
  }
  if (message.type === "readm-dash-manifest" || message.type === "readm-hls-manifest" || message.type === "readm-manifest-text") {
    fetchDashManifest(message.url, message.referrer).then(sendResponse);
    return true; // async response
  }
  if (message.type === "readm-measure-media") {
    measureMedia(message, sender)
      .then(sendResponse)
      .catch(() => sendResponse({ ok: false, error: "measure failed" }));
    return true; // async response
  }
  if (message.type === "readm-config-request") {
    getCaptureRules()
      .then((rules) => sendResponse(captureRulesReply(rules)))
      .catch(() => sendResponse({ ok: false, error: "config unavailable" }));
    return true; // async response
  }
  if (message.type === "readm-takeover") {
    const url = typeof message.url === "string" ? message.url : "";
    if (!/^https?:/i.test(url)) {
      sendResponse({ ok: false, ignored: true, error: "not capturable" });
      return false;
    }
    const referrer = message.referrer || (sender.tab && sender.tab.url) || "";
    const forced = message.forced === true;
    const name = typeof message.name === "string" && message.name ? message.name : downloadName(url);
    getCaptureRules().then((rules) => {
      if (!forced && !isCapturableUrl(url, "", name, rules)) {
        // The page listener already cancelled the click; it will navigate so
        // the browser can handle this excluded type/site normally.
        sendResponse({ ok: false, ignored: true, error: "filtered" });
        return;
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
  if (message.type === "readm-fallback") {
    const url = typeof message.url === "string" ? message.url : "";
    const until = Date.now() + FALLBACK_TTL_MS;
    if (/^https?:/i.test(url)) fallbackUntil.set(url, until);
    if (sender.tab && sender.tab.id >= 0) fallbackTabs.set(sender.tab.id, until);
    sendResponse({ ok: true });
    return false;
  }
  if (message.type !== "readm-media") return;
  onMediaBatch(sender, message.items).then(sendResponse);
  return true; // async response
});
