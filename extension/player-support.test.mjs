import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const mediaSource = readFileSync(join(here, "media.js"), "utf8");

function makeElement(tag, overrides = {}) {
  const attrs = {};
  const el = {
    tagName: (tag || "div").toUpperCase(),
    style: {},
    dataset: {},
    classList: { add: () => {}, remove: () => {}, toggle: () => {} },
    append: () => {},
    appendChild: () => {},
    removeChild: () => {},
    replaceChildren: () => {},
    setAttribute: (k, v) => { attrs[k] = String(v); },
    getAttribute: (k) => (k in attrs ? attrs[k] : ""),
    hasAttribute: (k) => k in attrs,
    addEventListener: () => {},
    removeEventListener: () => {},
    querySelector: () => null,
    querySelectorAll: () => [],
    closest: () => null,
    contains: () => false,
    attachShadow: () => makeElement("shadow"),
    ...overrides
  };
  return el;
}

function makeVideo({ src = "", currentSrc = "", sources = [], rect = null, ownerDocument = null, paused = false, currentTime = 5 } = {}) {
  const sourceEls = sources.map((s) =>
    makeElement("source", {
      getAttribute: (k) => (k === "src" ? (s.src || "") : (k === "type" ? (s.type || "") : "")),
      src: s.src || ""
    })
  );
  const videoRect = rect || { left: 0, top: 0, right: 640, bottom: 360, width: 640, height: 360 };
  return makeElement("video", {
    src,
    currentSrc,
    duration: 30,
    videoHeight: 720,
    paused,
    currentTime,
    ownerDocument,
    getAttribute: (k) => (k === "src" ? src : ""),
    getBoundingClientRect: () => videoRect,
    querySelectorAll: (sel) => (sel === "source" ? sourceEls : [])
  });
}

function createMediaSandbox({
  querySelector = () => null,
  querySelectorAll = () => [],
  href = "https://example.test/page",
  hostname = "example.test",
  pathname = "/page",
  isTop = true
} = {}) {
  const messages = [];
  const doc = {
    title: "Test Player",
    baseURI: href,
    readyState: "complete",
    documentElement: makeElement("html"),
    body: makeElement("body"),
    createElement: (tag) => makeElement(tag),
    addEventListener: () => {},
    querySelector,
    querySelectorAll
  };
  const win = {
    innerWidth: 1280,
    innerHeight: 720,
    requestAnimationFrame: () => 0,
    addEventListener: () => {},
    removeEventListener: () => {},
    dispatchEvent: () => {},
    postMessage: () => {}
  };
  win.top = isTop ? win : {};
  const location = { href, hostname, pathname };
  const sandbox = {
    window: win,
    document: doc,
    location,
    URL,
    URLSearchParams,
    Node: { TEXT_NODE: 3 },
    console,
    Set,
    Map,
    Array,
    Object,
    RegExp,
    String,
    Number,
    Math,
    parseInt,
    Date,
    Promise,
    setInterval: () => 0,
    clearInterval: () => 0,
    setTimeout: () => 0,
    clearTimeout: () => 0,
    requestAnimationFrame: () => 0,
    MutationObserver: class { constructor() {} observe() {} disconnect() {} },
    decodeURIComponent,
    encodeURIComponent,
    ReadmMediaPolicy: {
      filterCandidates: (list) => list,
      panelSuppressed: () => false,
      normalizeMinSizeMb: () => 1,
      normalizeAllowTs: () => true,
      hlsContainerLabel: () => "MP4",
      containerExtension: () => ".mp4"
    },
    chrome: {
      runtime: {
        id: "test-ext",
        lastError: null,
        sendMessage(msg, cb) {
          messages.push(msg);
          if (cb) cb({ ok: true });
        }
      }
    }
  };
  sandbox.globalThis = sandbox;
  vm.createContext(sandbox);
  vm.runInContext(mediaSource, sandbox, { filename: "media.js" });
  return { sandbox, api: win.__gannetMedia, messages, host: win.__gannetMedia.host };
}

let checks = 0;
function check(cond, msg) {
  assert.ok(cond, msg);
  checks++;
}
function equal(actual, expected, msg) {
  assert.equal(actual, expected, msg);
  checks++;
}

// 1. Direct media URL containing /v/
{
  const url = "https://cdn.example.test/v/12345/clip.mp4";
  const video = makeVideo({ currentSrc: url });
  const { api } = createMediaSandbox({
    querySelector: (sel) => (sel === "video" ? video : null),
    querySelectorAll: (sel) => (sel.includes("video") ? [video] : [])
  });
  const items = api.items();
  check(items.some((it) => it.url === url), "Accepts direct media URL containing /v/");
}

// 2. Extensionless <video currentSrc="https://cdn.example.test/stream/abc123">
{
  const url = "https://cdn.example.test/stream/abc123";
  const video = makeVideo({ currentSrc: url });
  const { api } = createMediaSandbox({
    querySelector: (sel) => (sel === "video" ? video : null),
    querySelectorAll: (sel) => (sel.includes("video") ? [video] : [])
  });
  const match = api.items().find((it) => it.url === url);
  check(Boolean(match), "Accepts extensionless video currentSrc");
  equal(match.kind, "video", "Extensionless video currentSrc has kind video");
}

// 3. Extensionless <source src="https://cdn.example.test/media/abc" type="video/mp4">
{
  const url = "https://cdn.example.test/media/abc";
  const video = makeVideo({
    src: "",
    currentSrc: "",
    sources: [{ src: url, type: "video/mp4" }]
  });
  const { api } = createMediaSandbox({
    querySelector: (sel) => (sel === "video" ? video : null),
    querySelectorAll: (sel) => (sel.includes("video") ? [video] : [])
  });
  const match = api.items().find((it) => it.url === url);
  check(Boolean(match), "Accepts extensionless <source> with video/mp4 type");
  equal(match.kind, "video", "Extensionless <source> has kind video");
}

// 4. Video inside an open shadow root
{
  const url = "https://cdn.example.test/shadow/clip.mp4";
  const shadowVideo = makeVideo({ currentSrc: url, paused: false, currentTime: 3 });
  const shadowRoot = makeElement("shadow", {
    querySelectorAll: (sel) => (sel.includes("video") ? [shadowVideo] : [])
  });
  const shadowHost = makeElement("custom-player", { shadowRoot });
  const { api, host } = createMediaSandbox({
    querySelector: () => null,
    querySelectorAll: (sel) => {
      if (sel === "*") return [shadowHost];
      return [];
    }
  });
  const items = api.items();
  check(items.some((it) => it.url === url), "Detects video inside open shadow root");
  check(api.panelItems().some((it) => it.url === url), "panelItems includes open shadow root video");
  equal(host.style.display, "block", "Shows panel for video inside open shadow root");
}

// 5. Video inside a same-origin iframe
{
  const url = "https://cdn.example.test/v/9/clip.mp4";
  const iframeDoc = {
    querySelectorAll: (sel) => (sel.includes("video") ? [iframeVideo] : []),
    querySelector: (sel) => (sel === "video" ? iframeVideo : null)
  };
  const iframeVideo = makeVideo({
    currentSrc: url,
    ownerDocument: iframeDoc,
    paused: false,
    currentTime: 2,
    rect: { left: 0, top: 0, right: 640, bottom: 360, width: 640, height: 360 }
  });
  const iframeEl = makeElement("iframe", {
    contentDocument: iframeDoc,
    getBoundingClientRect: () => ({ left: 100, top: 60, right: 740, bottom: 420, width: 640, height: 360 })
  });
  const { api, host } = createMediaSandbox({
    querySelector: () => null,
    querySelectorAll: (sel) => {
      if (sel === "*") return [iframeEl];
      if (sel === "iframe, frame") return [iframeEl];
      return [];
    }
  });
  const items = api.items();
  check(items.some((it) => it.url === url), "Detects video inside same-origin iframe");
  equal(host.style.display, "block", "Shows panel for video inside same-origin iframe");
  equal(host.style.transform, "translate3d(112px, 72px, 0)", "Offsets iframe video panel position by frame rect plus padding");
  check(!String(host.style.transform || "").includes("NaN"), "Iframe panel transform has no NaN");
}

// 6. Network-only fallback (top frame, no videos, no iframes)
{
  const url = "https://cdn.example.test/media/movie.mp4";
  const { api, host } = createMediaSandbox({
    querySelector: () => null,
    querySelectorAll: () => [],
    isTop: true
  });
  api.setStreams([{ url, kind: "video", stream: "", size: 5000000 }]);
  api.scan();
  check(api.panelItems().some((it) => it.url === url), "Network-only stream appears in panelItems");
  equal(host.style.display, "block", "Docked fallback shows panel when only network streams exist");
  check(String(host.style.transform || "").includes("translate3d("), "Docked panel transform uses translate3d");
  check(!String(host.style.transform || "").includes("NaN"), "Docked panel transform has no NaN");
}

// 7. sendItems includes referrer equal to location.href
{
  const url = "https://cdn.example.test/media/video.mp4";
  const video = makeVideo({ currentSrc: url });
  const { api, messages } = createMediaSandbox({
    querySelector: (sel) => (sel === "video" ? video : null),
    querySelectorAll: (sel) => (sel.includes("video") ? [video] : [])
  });
  const candidate = api.items().find((it) => it.url === url);
  check(Boolean(candidate), "Candidate exists before sendItems");
  api.sendItems([candidate]);
  const mediaMsg = messages.find((m) => m && m.type === "gannet-media");
  check(Boolean(mediaMsg), "sendItems sends gannet-media message");
  equal(mediaMsg.items[0].referrer, "https://example.test/page", "gannet-media item includes location.href referrer");
}

// 8. Additional guards: HLS mime rejected in <source>, parent with iframes hides docked fallback
{
  const hlsUrl = "https://cdn.example.test/live/master";
  const video = makeVideo({
    sources: [{ src: hlsUrl, type: "application/vnd.apple.mpegurl" }]
  });
  const { api } = createMediaSandbox({
    querySelector: (sel) => (sel === "video" ? video : null),
    querySelectorAll: (sel) => (sel.includes("video") ? [video] : [])
  });
  check(!api.items().some((it) => it.url === hlsUrl), "Rejects HLS mime source so network capture handles it");

  const crossIframe = makeElement("iframe", { contentDocument: null });
  const parent = createMediaSandbox({
    querySelector: () => null,
    querySelectorAll: (sel) => (sel === "iframe, frame" ? [crossIframe] : []),
    isTop: true
  });
  parent.api.setStreams([{ url: "https://cdn.example.test/media/movie.mp4", kind: "video", stream: "", size: 5000000 }]);
  parent.api.scan();
  equal(parent.host.style.display, "none", "Parent frame with iframe does not show docked fallback panel");
}

// 9. Trusted extensionless /v/ URL accepted; untrusted meta og:video /v/ rejected
{
  const url = "https://cdn.example.test/v/abc123";
  const video = makeVideo({ currentSrc: url });
  const trusted = createMediaSandbox({
    querySelector: (sel) => (sel === "video" ? video : null),
    querySelectorAll: (sel) => (sel.includes("video") ? [video] : [])
  });
  const match = trusted.api.items().find((it) => it.url === url);
  check(Boolean(match), "Accepts trusted extensionless /v/ video currentSrc");
  equal(match.kind, "video", "Trusted extensionless /v/ video has kind video");

  const metaEl = makeElement("meta", {
    getAttribute: (k) => (k === "property" ? "og:video" : (k === "content" ? url : ""))
  });
  const otherUrl = "https://cdn.example.test/other.mp4";
  const otherVideo = makeVideo({ currentSrc: otherUrl });
  const untrusted = createMediaSandbox({
    querySelector: (sel) => (sel === "video" ? otherVideo : null),
    querySelectorAll: (sel) => {
      if (sel === "meta[property], meta[name]") return [metaEl];
      if (sel.includes("video")) return [otherVideo];
      return [];
    }
  });
  const untrustedItems = untrusted.api.items();
  check(untrustedItems.some((it) => it.url === otherUrl), "Selector dispatch still collects video elements");
  check(!untrustedItems.some((it) => it.url === url), "Rejects untrusted extensionless /v/ meta og:video URL");
}

// 10. Same-origin iframe resolves relative video src against iframeDoc.baseURI
{
  const iframeDoc = {
    baseURI: "https://frame.example.test/player/index.html",
    querySelectorAll: (sel) => (sel.includes("video") ? [iframeVideo] : []),
    querySelector: (sel) => (sel === "video" ? iframeVideo : null)
  };
  const iframeVideo = makeVideo({
    src: "media/v.mp4",
    currentSrc: "",
    ownerDocument: iframeDoc,
    paused: false,
    currentTime: 2,
    rect: { left: 0, top: 0, right: 640, bottom: 360, width: 640, height: 360 }
  });
  const iframeEl = makeElement("iframe", {
    contentDocument: iframeDoc,
    getBoundingClientRect: () => ({ left: 100, top: 60, right: 740, bottom: 420, width: 640, height: 360 })
  });
  const { api } = createMediaSandbox({
    querySelector: () => null,
    querySelectorAll: (sel) => {
      if (sel === "*") return [iframeEl];
      if (sel === "iframe, frame") return [iframeEl];
      return [];
    }
  });
  check(
    api.items().some((it) => it.url === "https://frame.example.test/player/media/v.mp4"),
    "Resolves relative iframe video src against iframeDoc.baseURI"
  );
}

// 11. Fragment-like HLS master URL is kept for manifest parsing while plain fragment stays filtered
{
  const masterUrl = "https://cdn.example.test/range/master.m3u8";
  const { api } = createMediaSandbox({
    querySelector: () => null,
    querySelectorAll: () => []
  });
  api.setStreams([
    { url: masterUrl, kind: "stream", stream: "hls", name: "master.m3u8", size: 0 },
    { url: "https://cdn.example.test/media/seg1.m4s", kind: "video", stream: "", name: "seg1.m4s", size: 0 }
  ]);
  const initialItems = api.items();
  check(initialItems.some((it) => it.url === masterUrl && it.stream === "hls"), "Unparsed HLS master URL is shown as fallback hls candidate");
  check(!initialItems.some((it) => it.url.includes("seg1.m4s")), "Plain media fragment is not shown");

  const masterText = [
    "#EXTM3U",
    "#EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360,CODECS=\"avc1.4d401f,mp4a.40.2\"",
    "low/index.m3u8",
    "#EXT-X-STREAM-INF:BANDWIDTH=2800000,RESOLUTION=1280x720,CODECS=\"avc1.4d401f,mp4a.40.2\"",
    "high/index.m3u8"
  ].join("\n");
  equal(api.setHlsManifest(masterUrl, masterText), true, "setHlsManifest parses fragment-like HLS master");

  const parsedItems = api.items();
  const lowUrl = "https://cdn.example.test/range/low/index.m3u8";
  const highUrl = "https://cdn.example.test/range/high/index.m3u8";
  const lowItem = parsedItems.find((it) => it.url === lowUrl);
  const highItem = parsedItems.find((it) => it.url === highUrl);
  check(Boolean(lowItem), "items includes low HLS variant under fragment-like master path");
  equal(lowItem.stream, "hls", "Low HLS variant has stream hls");
  equal(lowItem.kind, "video", "Low HLS variant has kind video");
  check(Boolean(highItem), "items includes high HLS variant under fragment-like master path");
  equal(highItem.stream, "hls", "High HLS variant has stream hls");
  equal(highItem.kind, "video", "High HLS variant has kind video");
  check(!parsedItems.some((it) => it.url.includes("seg1.m4s")), "items still excludes plain fragment seg1.m4s");
  check(!parsedItems.some((it) => it.url === masterUrl), "items does not emit raw master manifest URL");
  check(api.panelItems().some((it) => it.url === highUrl), "panelItems includes high HLS variant with unknown size");
}

console.log(`player-support: ${checks} checks passed`);
