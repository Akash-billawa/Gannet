import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const bgSource = readFileSync(join(here, "background.js"), "utf8");

// Mock Chrome APIs required by background.js
const sandbox = {
  URL,
  TextEncoder,
  console,
  setTimeout,
  clearTimeout,
  Date,
  Math,
  parseInt,
  Number,
  String,
  Set,
  Map,
  Array,
  RegExp,
  setInterval: () => 0,
  clearInterval: () => 0,
  setTimeout: () => 0,
  clearTimeout: () => 0,
  MutationObserver: class { constructor() {} observe() {} disconnect() {} },
  decodeURIComponent,
  encodeURIComponent,
  chrome: {
    runtime: {
      onMessage: { addListener: () => {} },
      onInstalled: { addListener: () => {} },
      onStartup: { addListener: () => {} },
      sendMessage: () => {},
      sendNativeMessage: () => {},
      getURL: () => "chrome-extension://test/"
    },
    storage: {
      local: {
        get: async () => ({}),
        set: async () => ({})
      }
    },
    downloads: {
      search: async () => [],
      cancel: async () => {},
      erase: async () => {},
      onCreated: { addListener: () => {} },
      onChanged: { addListener: () => {} }
    },
    contextMenus: {
      removeAll: (cb) => cb && cb(),
      create: () => {},
      onClicked: { addListener: () => {} }
    },
    webRequest: {
      onBeforeRequest: { addListener: () => {} },
      onHeadersReceived: { addListener: () => {} },
      onCompleted: { addListener: () => {} },
      onErrorOccurred: { addListener: () => {} }
    },
    action: {
      setBadgeText: () => {},
      setBadgeBackgroundColor: () => {},
      onClicked: { addListener: () => {} }
    },
    tabs: {
      query: async () => [],
      onUpdated: { addListener: () => {} },
      onRemoved: { addListener: () => {} }
    },
    cookies: {
      getAll: async () => []
    }
  }
};

vm.createContext(sandbox);
vm.runInContext(bgSource, sandbox, { filename: "background.js" });

const { downloadName, sanitizeFileName, extensionFromName } = sandbox;

let checks = 0;
function equal(actual, expected, desc) {
  assert.equal(actual, expected, desc);
  checks++;
}

// 1. Query parameter extraction
equal(
  downloadName("https://example.com/api/get?file=Report_2026.pdf&token=abc"),
  "Report_2026.pdf",
  "Extracts filename from 'file' query parameter"
);

equal(
  downloadName("https://example.com/download.php?filename=Setup_v2.0.exe"),
  "Setup_v2.0.exe",
  "Extracts filename from 'filename' query parameter"
);

equal(
  downloadName("https://storage.googleapis.com/b/o?response-content-disposition=attachment%3B+filename%3D%22Data_Export.csv%22"),
  "Data_Export.csv",
  "Extracts filename from 'response-content-disposition'"
);

equal(
  downloadName("https://example.com/s3/doc?response-content-disposition=inline%3Bfilename*%3DUTF-8%27%27Financial%2520Summary.xlsx"),
  "Financial Summary.xlsx",
  "Extracts filename from RFC 5987 filename* UTF-8 parameter"
);

// 2. Trailing slashes in URL
equal(
  downloadName("https://example.com/builds/release-v1.4.zip/"),
  "release-v1.4.zip",
  "Handles trailing slash in URL"
);

// 3. Context menu / anchor hintText
equal(
  downloadName("https://example.com/dl/9841", "Ubuntu_24.04_LTS.iso (4.2 GB)"),
  "Ubuntu_24.04_LTS.iso",
  "Extracts filename from link text hint, stripping size annotation"
);

// 4. Sanitize file name & double extension prevention
equal(
  sanitizeFileName("video.mp4", "mp4"),
  "video.mp4",
  "Does not duplicate extension when extension is already present"
);

equal(
  sanitizeFileName("archive.tar.gz", "gz"),
  "archive.tar.gz",
  "Keeps existing .tar.gz intact"
);

// 5. Windows reserved device names
equal(
  sanitizeFileName("CON.txt"),
  "file_CON.txt",
  "Escapes Windows reserved name CON"
);

equal(
  sanitizeFileName("aux.pdf"),
  "file_aux.pdf",
  "Escapes Windows reserved name AUX"
);

// 6. HTML entities decoding
equal(
  sanitizeFileName("Rock &amp; Roll: Live &quot;Concert&quot;.mp4"),
  "Rock & Roll- Live 'Concert'.mp4",
  "Decodes HTML entities and replaces invalid filesystem characters"
);

// 7. Path backwards traversal (ignoring generic script endings)
equal(
  downloadName("https://example.com/downloads/Installer_x64.exe/download"),
  "Installer_x64.exe",
  "Traverses backwards past generic 'download' segment"
);

// 8. Extension extraction requires at least one letter
equal(extensionFromName("2405.17238"), "", "Rejects arXiv numeric suffix as extension");
equal(extensionFromName("2405.17238v3.pdf"), "pdf", "Extracts pdf extension after versioned arXiv id");
equal(extensionFromName("archive.tar.gz"), "gz", "Extracts final extension from multi-dot filename");
equal(extensionFromName("file.123"), "", "Rejects all-numeric pseudo-extension");

// --- Tests for media.js safeFileName & cleanTitle ---
const mediaSource = readFileSync(join(here, "media.js"), "utf8");
function mockElement(tag) {
  const el = {
    tagName: (tag || "div").toUpperCase(),
    style: {},
    dataset: {},
    classList: { add: () => {}, remove: () => {} },
    replaceChildren: () => {},
    appendChild: () => {},
    removeChild: () => {},
    setAttribute: () => {},
    getAttribute: () => "",
    hasAttribute: () => false,
    addEventListener: () => {},
    removeEventListener: () => {},
    querySelector: () => null,
    querySelectorAll: () => [],
    attachShadow: () => mockElement("shadow")
  };
  return el;
}

const mediaSandbox = {
  window: { addEventListener: () => {} },
  document: {
    title: "Sample Page",
    addEventListener: () => {},
    querySelectorAll: () => [],
    querySelector: () => null,
    createElement: mockElement,
    documentElement: mockElement("html")
  },
  location: { href: "https://example.com/watch", hostname: "example.com", pathname: "/watch" },
  URL,
  console,
  Set,
  Map,
  Array,
  RegExp,
  String,
  Math,
  parseInt,
  Date,
  setInterval: () => 0,
  clearInterval: () => 0,
  setTimeout: () => 0,
  clearTimeout: () => 0,
  MutationObserver: class { constructor() {} observe() {} disconnect() {} },
  decodeURIComponent,
  encodeURIComponent,
  ReadmMediaPolicy: {
    filterCandidates: (list) => list,
    panelSuppressed: () => false,
    normalizeMinSizeMb: () => 1,
    normalizeAllowTs: () => true
  },
  chrome: sandbox.chrome
};
mediaSandbox.addEventListener = () => {};
mediaSandbox.globalThis = mediaSandbox;
mediaSandbox.window = mediaSandbox;

vm.createContext(mediaSandbox);
vm.runInContext(mediaSource, mediaSandbox, { filename: "media.js" });

const {
  cleanTitle,
  safeFileName: mediaSafeFileName,
  formatDownloadFileName,
  extOf: mediaExtOf,
  parseTelegramStreamInfo: mediaParseTg,
  isTelegramSwUrl: mediaIsTgSw
} = mediaSandbox.__gannetMediaTest;

// 8. cleanTitle stripping site branding and notification counters
equal(
  cleanTitle("(99+) Stranger Things Season 4 - Netflix"),
  "Stranger Things Season 4",
  "Strips notification counter and Netflix site branding"
);

equal(
  cleanTitle("Awesome Music Video - YouTube"),
  "Awesome Music Video",
  "Strips YouTube branding"
);

equal(
  cleanTitle("Breaking News: Space Launch &amp; Landing - Twitter"),
  "Breaking News: Space Launch & Landing",
  "Decodes HTML entities and strips Twitter branding"
);

// 9. mediaSafeFileName double extension guard & length clamping
equal(
  mediaSafeFileName("Inception.2010.mp4", "mp4"),
  "Inception.2010.mp4",
  "Never creates Inception.2010.mp4.mp4"
);

equal(
  mediaSafeFileName("Episode 01: The Beginning (HD)", "mkv"),
  "Episode 01- The Beginning (HD).mkv",
  "Replaces colon with hyphen and appends clean extension"
);

equal(
  formatDownloadFileName({ height: 1080 }, "The Matrix"),
  "The Matrix - 1080p HD.mp4",
  "Formats resolution correctly into filename"
);

equal(
  formatDownloadFileName({ height: 2160 }, "Nature Documentary.mp4"),
  "Nature Documentary - 2160p 4K.mp4",
  "Strips existing .mp4 from title before appending quality and extension"
);

const nativeMessages = [];
sandbox.chrome.runtime.sendNativeMessage = async (host, message) => {
  nativeMessages.push({ host, message });
  return { ok: true };
};
const envelope = sandbox.captureEnvelope("CaptureDownloadRequest", { url: "https://example.org/file.zip" });
equal(envelope.protocolVersion, 1, "Capture envelope is versioned");
equal(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(envelope.messageId), true, "Capture envelope has a GUID message id");
equal(envelope.type, "CaptureDownloadRequest", "Capture envelope preserves the message type");
equal(envelope.sourceBrowser, "chromium", "Capture envelope identifies the browser family");
const nativeReply = await sandbox.sendNativeCapture(envelope);
equal(nativeReply.ok, true, "Native capture returns the host acknowledgement");
equal(nativeMessages.length, 1, "Native capture sends one envelope");
equal(nativeMessages[0].host, "com.gannet.host", "Native capture uses the stable host id");
const oversized = await sandbox.sendNativeCapture(sandbox.captureEnvelope("Ping", { text: "x".repeat(256 * 1024) }));
equal(oversized.ok, false, "Oversized capture is rejected before native messaging");
equal(oversized.error, "ERR_FRAME_TOO_LARGE", "Oversized capture returns the protocol error code");
equal(nativeMessages.length, 1, "Oversized capture is not sent to the native host");

// WhatsApp and Telegram blob and traffic filtering tests
const { isCapturableBlob, isCapturableDataUrl, isWhatsAppTraffic, isTelegramDownload, getBlobCleanName, mimeExtension } = sandbox;
equal(isTelegramDownload({ url: "https://web.telegram.org/k/d/72322117" }), true, "Identifies Telegram Web K ServiceWorker stream download");
equal(isTelegramDownload({ url: "https://web.telegram.org/a/d/72322117" }), true, "Identifies Telegram Web A stream download");
equal(isTelegramDownload({ url: "blob:https://web.telegram.org/d00e0ad0-0db5-4025-b6de-30c852ab2d4f" }), true, "Identifies Telegram blob download");
equal(isTelegramDownload({ url: "https://web.telegram.org/k/stream/video" }), true, "Identifies Telegram stream route");
equal(isTelegramDownload({ url: "https://example.com/test.zip", referrer: "https://google.com" }), false, "Rejects normal non-telegram download");

equal(isWhatsAppTraffic("https://media.fblr4-4.fna.whatsapp.net/v/t62.7118-24/890610978.enc"), true, "Identifies whatsapp.net as WhatsApp traffic");
equal(isWhatsAppTraffic("https://web.whatsapp.com/"), true, "Identifies web.whatsapp.com as WhatsApp traffic");
equal(isWhatsAppTraffic("https://cdn.example.com/file.enc"), true, "Identifies .enc payload as encrypted traffic");
equal(isWhatsAppTraffic("https://example.com/video.mp4", "https://web.whatsapp.com"), true, "Identifies WhatsApp initiator");
equal(isWhatsAppTraffic("https://example.com/video.mp4", "https://example.com"), false, "Permits non-WhatsApp traffic");

equal(isCapturableBlob({ url: "blob:https://web.whatsapp.com/d00e0ad0-0db5-4025-b6de-30c852ab2d4f", filename: "d00e0ad0-0db5-4025-b6de-30c852ab2d4f" }), false, "Rejects bare UUID blob without extension");
equal(isCapturableBlob({ url: "blob:https://web.whatsapp.com/d00e0ad0-0db5-4025-b6de-30c852ab2d4f", filename: "" }), false, "Rejects empty filename blob");
equal(isCapturableBlob({ url: "https://web.whatsapp.com/video.mp4", filename: "video.mp4" }), false, "Rejects non-blob url in isCapturableBlob");
equal(isCapturableBlob({ url: "blob:https://web.whatsapp.com/d00e0ad0-0db5-4025-b6de-30c852ab2d4f", filename: "WhatsApp Video 2026-11-22 at 6.45.09 PM.mp4" }), true, "Accepts real WhatsApp user download with mp4 extension");
equal(isCapturableBlob({ url: "blob:https://web.whatsapp.com/d00e0ad0-0db5-4025-b6de-30c852ab2d4f", filename: "Document.pdf" }), true, "Accepts real WhatsApp user download with pdf extension");
equal(isCapturableBlob({ url: "blob:https://web.whatsapp.com/d00e0ad0-0db5-4025-b6de-30c852ab2d4f", filename: "WhatsApp Video 2026-11-22", mime: "video/mp4" }), true, "Accepts blob with video/mp4 mime even if filename lacks extension");

equal(isCapturableBlob({ url: "blob:https://web.telegram.org/d00e0ad0-0db5-4025-b6de-30c852ab2d4f", filename: "CapCraft v0.0.1_oft_android.apk" }), true, "Accepts Telegram Web APK download");
equal(isCapturableBlob({ url: "blob:https://web.telegram.org/d00e0ad0-0db5-4025-b6de-30c852ab2d4f", filename: "Spoof Root Temporary.zip" }), true, "Accepts Telegram Web ZIP download");
equal(isCapturableBlob({ url: "blob:https://web.telegram.org/d00e0ad0-0db5-4025-b6de-30c852ab2d4f", filename: "d00e0ad0-0db5-4025-b6de-30c852ab2d4f", mime: "application/vnd.android.package-archive" }), true, "Accepts Telegram blob with apk mime");

equal(getBlobCleanName({ filename: "C:\\Downloads\\WhatsApp Video 2026-11-22 at 6.45.09 PM.mp4" }), "WhatsApp Video 2026-11-22 at 6.45.09 PM.mp4", "Extracts clean basename from full disk path");
equal(getBlobCleanName({ filename: "CapCraft v0.0.1_oft_android.apk" }), "CapCraft v0.0.1_oft_android.apk", "Preserves Telegram clean filename");
equal(getBlobCleanName({ filename: "photo", mime: "image/jpeg" }), "photo.jpg", "Appends .jpg from image/jpeg mime");

equal(mimeExtension("image/svg+xml"), "svg", "Maps image/svg+xml to svg");
equal(mimeExtension("font/woff2"), "woff2", "Maps font/woff2 to woff2");
equal(mimeExtension("image/vnd.microsoft.icon"), "ico", "Maps image/vnd.microsoft.icon to ico");

const defaultRules = sandbox.normalizeCaptureRules(null);
equal(defaultRules.types.has("svg"), true, "Default capture rules include svg");
equal(defaultRules.types.has("png"), true, "Default capture rules include png");
equal(defaultRules.types.has("woff2"), true, "Default capture rules include woff2");

equal(
  isCapturableDataUrl({ url: "data:image/svg+xml;charset=utf-8,%3Csvg%3E%3C/svg%3E", filename: "C:\\Downloads\\icon.svg" }),
  true,
  "Accepts data: SVG download with filename"
);
equal(
  isCapturableDataUrl({ url: "data:image/svg+xml;charset=utf-8,%3Csvg%3E%3C/svg%3E" }),
  true,
  "Accepts data: SVG download without filename via data media type"
);
equal(
  isCapturableDataUrl({ url: "data:image/png;base64,iVBORw0KGgo=", filename: "pixel.png" }),
  true,
  "Accepts data: PNG download"
);
equal(
  isCapturableDataUrl({ url: "data:text/html;charset=utf-8,%3Chtml%3E", filename: "page.html" }),
  false,
  "Rejects data: HTML download"
);
equal(
  isCapturableDataUrl({ url: "https://example.com/icon.svg", filename: "icon.svg" }),
  false,
  "Rejects non-data URL in isCapturableDataUrl"
);
equal(
  isCapturableDataUrl({ url: "data:application/octet-stream;base64,AA==", filename: "download" }),
  false,
  "Rejects extensionless data: octet-stream download"
);
equal(
  isCapturableDataUrl(
    { url: "data:image/svg+xml;charset=utf-8,%3Csvg%3E%3C/svg%3E", filename: "C:\\Downloads\\icon.svg" },
    sandbox.normalizeCaptureRules({ fileTypes: ["pdf"] })
  ),
  false,
  "Rejects data: SVG download when svg is excluded from custom rules"
);

// 10. Telegram Web Service Worker stream/progressive URL parsing & extension accuracy
const tgStreamWithName = "https://web.telegram.org/k/stream/%7B%22dcId%22%3A2%2C%22size%22%3A85226370%2C%22mimeType%22%3A%22video%2Fmp4%22%2C%22fileName%22%3A%22clip.mp4%22%7D";
const tgStreamNoName = "https://web.telegram.org/k/stream/%7B%22dcId%22%3A2%2C%22size%22%3A85226370%2C%22mimeType%22%3A%22video%2Fmp4%22%7D";
const tgProgressive = "https://web.telegram.org/a/progressive/document12345";
const tgCdnDirect = "https://cdn1.telesco.pe/file/abc123.mp4";

equal(mediaExtOf(tgStreamWithName), "mp4", "Extracts clean mp4 extension from Telegram stream JSON instead of mp4%22%7d");
equal(mediaExtOf(tgStreamNoName), "mp4", "Falls back to mimeType mp4 extension for Telegram stream JSON without fileName");
equal(mediaExtOf("https://example.com/weird.mp4%22%7d"), "", "Rejects URL-encoded garbage as a file extension");
equal(mediaParseTg(tgStreamWithName).size, 85226370, "Extracts size from Telegram stream JSON");
equal(mediaParseTg(tgStreamWithName).fileName, "clip.mp4", "Extracts fileName from Telegram stream JSON");
equal(mediaIsTgSw(tgStreamWithName), true, "Identifies Telegram Web K /k/stream/ as SW URL");
equal(mediaIsTgSw(tgProgressive), true, "Identifies Telegram Web A /a/progressive/ as SW URL");
equal(mediaIsTgSw(tgCdnDirect), false, "Does not treat telesco.pe direct CDN URL as SW URL");
equal(downloadName(tgStreamWithName), "clip.mp4", "background downloadName extracts clean filename from Telegram stream JSON");
equal(downloadName(tgStreamNoName), "Telegram_media.mp4", "background downloadName falls back cleanly for Telegram stream JSON without fileName");
equal(sandbox.streamName(tgStreamWithName), "clip", "background streamName returns stem without raw JSON");
equal(isTelegramDownload({ url: "https://web.telegram.org/a/download/doc99" }), true, "Identifies Telegram Web A /a/download/ route");
equal(isTelegramDownload({ url: tgProgressive }), true, "Identifies Telegram Web A /a/progressive/ route");

console.log(`filename-accuracy: ${checks} checks passed`);
