import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const bgSource = readFileSync(join(here, "background.js"), "utf8");

function makeSandbox(options = {}) {
  const state = {
    nativeHandler: options.nativeHandler || (async () => ({ ok: true })),
    fetchHandler: options.fetchHandler || (async () => ({
      ok: true,
      headers: { get: () => null },
      body: null,
      text: async () => ""
    })),
    beforeRequestListeners: [],
    headersReceivedListeners: [],
    messageListeners: [],
    nativeCalls: [],
    badgeCalls: []
  };

  const sandbox = {
    URL,
    TextEncoder,
    TextDecoder,
    Uint8Array,
    ArrayBuffer,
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
    Object,
    RegExp,
    navigator: { userAgent: "Mozilla/5.0 Test" },
    setInterval: () => 0,
    clearInterval: () => 0,
    decodeURIComponent,
    encodeURIComponent,
    fetch: (url, init) => state.fetchHandler(url, init),
    chrome: {
      runtime: {
        id: "test-extension-id",
        lastError: null,
        onMessage: { addListener: (fn) => { state.messageListeners.push(fn); } },
        onInstalled: { addListener: () => {} },
        onStartup: { addListener: () => {} },
        sendMessage: () => {},
        sendNativeMessage: async (host, message) => {
          state.nativeCalls.push({ host, message });
          return state.nativeHandler(host, message);
        },
        getURL: (path) => "chrome-extension://test-extension-id/" + (path || "")
      },
      permissions: {
        contains: async () => true
      },
      storage: {
        local: {
          get: async () => ({}),
          set: async () => ({})
        }
      },
      downloads: {
        search: async () => [],
        cancel: (_id, cb) => { if (cb) cb(); },
        download: async () => 999,
        erase: async () => {},
        onCreated: { addListener: () => {} },
        onDeterminingFilename: { addListener: () => {} },
        onChanged: { addListener: () => {} }
      },
      contextMenus: {
        remove: (_id, cb) => { if (cb) cb(); },
        removeAll: (cb) => { if (cb) cb(); },
        create: () => {},
        onClicked: { addListener: () => {} }
      },
      webRequest: {
        onBeforeRequest: { addListener: (fn) => { state.beforeRequestListeners.push(fn); } },
        onHeadersReceived: { addListener: (fn) => { state.headersReceivedListeners.push(fn); } },
        onCompleted: { addListener: () => {} },
        onErrorOccurred: { addListener: () => {} }
      },
      action: {
        setBadgeText: (opts) => {
          state.badgeCalls.push(["text", opts]);
          return Promise.resolve();
        },
        setBadgeBackgroundColor: (opts) => {
          state.badgeCalls.push(["color", opts]);
          return Promise.resolve();
        },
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

  function sendMessage(message, sender = {}) {
    return new Promise((resolve, reject) => {
      const listener = state.messageListeners[0];
      if (!listener) {
        reject(new Error("onMessage listener not registered"));
        return;
      }
      let settled = false;
      const sendResponse = (reply) => {
        if (settled) return;
        settled = true;
        resolve(reply);
      };
      try {
        const ret = listener(message, sender, sendResponse);
        if (ret !== true && !settled) {
          resolve(undefined);
        }
      } catch (err) {
        reject(err);
      }
    });
  }

  return { sandbox, state, sendMessage };
}

let checks = 0;
function equal(actual, expected, desc) {
  assert.equal(actual, expected, desc);
  checks++;
}
function ok(value, desc) {
  assert.ok(value, desc);
  checks++;
}

// 1. Stream merge: tab bucket + origin (SW tabId -1) bucket both returned
{
  const { sandbox, state, sendMessage } = makeSandbox();
  const onBeforeRequest = state.beforeRequestListeners[0];
  ok(typeof onBeforeRequest === "function", "Registers onBeforeRequest listener");

  onBeforeRequest({
    tabId: 7,
    type: "media",
    url: "https://media.example.test/video.mp4",
    initiator: "https://site.example.test"
  });
  onBeforeRequest({
    tabId: -1,
    type: "media",
    url: "https://cdn.example.test/clip.webm",
    initiator: "https://site.example.test"
  });

  const reply = await sendMessage(
    { type: "gannet-streams" },
    { tab: { id: 7, url: "https://site.example.test/watch" } }
  );
  ok(reply && Array.isArray(reply.items), "gannet-streams returns items array");

  const urls = reply.items.map((it) => it.url);
  equal(urls.includes("https://media.example.test/video.mp4"), true, "Includes tab-bucket stream");
  equal(urls.includes("https://cdn.example.test/clip.webm"), true, "Includes origin-bucket stream alongside tab-bucket stream");
  equal(new Set(urls).size, urls.length, "Deduplicates merged streams by url");

  const tabEntry = reply.items.find((it) => it.url === "https://media.example.test/video.mp4");
  const originEntry = reply.items.find((it) => it.url === "https://cdn.example.test/clip.webm");
  equal("at" in tabEntry, false, "Tab-bucket entry does not gain an at field");
  equal(typeof originEntry.at, "number", "Origin-bucket entry records numeric at timestamp");

  // Origin entry expires after ORIGIN_STREAM_TTL_MS while tab entry remains
  const origNow = Date.now;
  const expiredAt = originEntry.at + 10 * 60 * 1000 + 1;
  sandbox.Date.now = () => expiredAt;
  try {
    const expiredReply = await sendMessage(
      { type: "gannet-streams" },
      { tab: { id: 7, url: "https://site.example.test/watch" } }
    );
    const expiredUrls = expiredReply.items.map((it) => it.url);
    equal(expiredUrls.includes("https://media.example.test/video.mp4"), true, "Tab-bucket stream is not expired by origin TTL");
    equal(expiredUrls.includes("https://cdn.example.test/clip.webm"), false, "Expired origin-bucket stream is skipped");
  } finally {
    sandbox.Date.now = origNow;
  }

  // Re-recording the same origin stream refreshes its timestamp
  const refreshedAt = originEntry.at + 5000;
  sandbox.Date.now = () => refreshedAt;
  try {
    onBeforeRequest({
      tabId: -1,
      type: "media",
      url: "https://cdn.example.test/clip.webm",
      initiator: "https://site.example.test"
    });
    const refreshedReply = await sendMessage(
      { type: "gannet-streams" },
      { tab: { id: 7, url: "https://site.example.test/watch" } }
    );
    const refreshedOrigin = refreshedReply.items.find((it) => it.url === "https://cdn.example.test/clip.webm");
    equal(refreshedOrigin.at, refreshedAt, "Updating existing origin entry refreshes at");
  } finally {
    sandbox.Date.now = origNow;
  }
}

// 2. Main-frame reset clears both tab bucket and origin bucket
{
  const { state, sendMessage } = makeSandbox();
  const onBeforeRequest = state.beforeRequestListeners[0];

  onBeforeRequest({
    tabId: 7,
    type: "media",
    url: "https://media.example.test/old-tab.mp4",
    initiator: "https://site.example.test"
  });
  onBeforeRequest({
    tabId: -1,
    type: "media",
    url: "https://cdn.example.test/old-origin.webm",
    initiator: "https://site.example.test"
  });

  onBeforeRequest({
    tabId: 7,
    type: "main_frame",
    url: "https://site.example.test/watch2"
  });

  const reply = await sendMessage(
    { type: "gannet-streams" },
    { tab: { id: 7, url: "https://site.example.test/watch2" } }
  );
  equal(reply.items.length, 0, "Main-frame navigation resets both tab and origin buckets");
}

// 3. Validated referrer in normalizeItem / onMediaBatch
{
  const { state, sendMessage } = makeSandbox();

  await sendMessage(
    {
      type: "gannet-media",
      items: [{
        url: "https://cdn.example.test/clip.mp4",
        referrer: "https://frame.example.test/embed/1",
        name: "clip.mp4",
        kind: "video"
      }]
    },
    {
      url: "https://frame.example.test/embed/1",
      tab: { id: 7, url: "https://site.example.test/watch" }
    }
  );

  let batches = state.nativeCalls.filter((c) => c.message && c.message.type === "BatchCaptureRequest");
  equal(batches.length, 1, "Records first BatchCaptureRequest");
  equal(
    batches[0].message.payload[0].referrer,
    "https://frame.example.test/embed/1",
    "Preserves valid https item referrer"
  );

  state.nativeCalls.length = 0;
  await sendMessage(
    {
      type: "gannet-media",
      items: [{
        url: "https://cdn.example.test/clip.mp4",
        referrer: "javascript:alert(1)",
        name: "clip.mp4",
        kind: "video"
      }]
    },
    {
      url: "chrome-extension://abc/popup.html",
      tab: { id: 7, url: "https://site.example.test/watch" }
    }
  );

  batches = state.nativeCalls.filter((c) => c.message && c.message.type === "BatchCaptureRequest");
  equal(batches.length, 1, "Records second BatchCaptureRequest");
  equal(
    batches[0].message.payload[0].referrer,
    "https://site.example.test/watch",
    "Rejects javascript: referrer and falls back past chrome-extension:// sender to tab URL"
  );

  // Non-http(s) item referrer and non-http(s) tab URL yield empty referrer
  state.nativeCalls.length = 0;
  await sendMessage(
    {
      type: "gannet-media",
      items: [{
        url: "https://cdn.example.test/clip.mp4",
        referrer: "data:text/html,hi",
        name: "clip.mp4",
        kind: "video"
      }]
    },
    {
      url: "chrome-extension://abc/popup.html",
      tab: { id: 7, url: "chrome://settings" }
    }
  );

  batches = state.nativeCalls.filter((c) => c.message && c.message.type === "BatchCaptureRequest");
  equal(batches.length, 1, "Records third BatchCaptureRequest");
  equal(
    batches[0].message.payload[0].referrer,
    "",
    "Never passes non-http(s) referrer through"
  );
}

// 4. Manifest ordering: HLS/DASH manifests classified before fragment filter
{
  const { state, sendMessage } = makeSandbox();
  const observeManifestResponse = state.headersReceivedListeners[0];
  ok(typeof observeManifestResponse === "function", "Registers observeManifestResponse listener");

  observeManifestResponse({
    tabId: 7,
    type: "xmlhttprequest",
    url: "https://cdn.example.test/range/master.m3u8",
    initiator: "https://site.example.test",
    statusCode: 200,
    responseHeaders: [{ name: "content-type", value: "application/vnd.apple.mpegurl" }]
  });
  observeManifestResponse({
    tabId: 7,
    type: "xmlhttprequest",
    url: "https://cdn.example.test/vid/avc1/manifest.mpd",
    initiator: "https://site.example.test",
    statusCode: 200,
    responseHeaders: [{ name: "content-type", value: "application/dash+xml" }]
  });
  // Actual media fragment must still be filtered out
  observeManifestResponse({
    tabId: 7,
    type: "xmlhttprequest",
    url: "https://cdn.example.test/range/chunk-1.m4s",
    initiator: "https://site.example.test",
    statusCode: 200,
    responseHeaders: [{ name: "content-type", value: "video/mp4" }]
  });

  const reply = await sendMessage(
    { type: "gannet-streams" },
    { tab: { id: 7, url: "https://site.example.test/watch" } }
  );

  const hlsItem = reply.items.find((it) => it.url === "https://cdn.example.test/range/master.m3u8");
  const dashItem = reply.items.find((it) => it.url === "https://cdn.example.test/vid/avc1/manifest.mpd");
  const fragItem = reply.items.find((it) => it.url.includes("chunk-1.m4s"));
  ok(hlsItem, "Captures HLS manifest whose path contains /range/");
  equal(hlsItem.stream, "hls", "Classifies HLS manifest as stream hls");
  ok(dashItem, "Captures DASH manifest whose path contains /vid/avc1/");
  equal(dashItem.stream, "dash", "Classifies DASH manifest as stream dash");
  equal(fragItem, undefined, "Still skips non-manifest media fragments");
}

// 5. Bounded fetchDashManifest (Content-Length cap, small text success, streaming reader cap & decode)
{
  const { state, sendMessage } = makeSandbox();

  // 5a. Oversized Content-Length rejected without reading body
  state.fetchHandler = async () => ({
    ok: true,
    headers: { get: (n) => (/content-length/i.test(n) ? "5242880" : null) },
    body: null,
    text: async () => { throw new Error("body should not be read"); }
  });
  let reply = await sendMessage({
    type: "gannet-dash-manifest",
    url: "https://cdn.example.test/manifest.mpd",
    referrer: "https://site.example.test/watch"
  });
  equal(reply.ok, false, "Rejects manifest with Content-Length > 4 MB");
  equal(reply.error, "manifest too large", "Returns manifest too large for oversized Content-Length");

  // 5b. Small response falls back to response.text()
  state.fetchHandler = async () => ({
    ok: true,
    headers: { get: () => null },
    body: null,
    text: async () => "<MPD></MPD>"
  });
  reply = await sendMessage({
    type: "gannet-dash-manifest",
    url: "https://cdn.example.test/manifest.mpd",
    referrer: "https://site.example.test/watch"
  });
  equal(reply.ok, true, "Accepts small manifest response");
  equal(reply.text, "<MPD></MPD>", "Returns small manifest text");

  // 5c. Streaming reader exceeding 4 MB cancels reader and releases lock
  let cancelled = false;
  let released = false;
  let reads = 0;
  const bigChunk = new Uint8Array(2 * 1024 * 1024 + 1);
  state.fetchHandler = async () => ({
    ok: true,
    headers: { get: () => null },
    body: {
      getReader: () => ({
        read: async () => {
          reads++;
          if (reads <= 3) return { done: false, value: bigChunk };
          return { done: true, value: undefined };
        },
        cancel: async () => { cancelled = true; },
        releaseLock: () => { released = true; }
      })
    },
    text: async () => { throw new Error("text() should not be used when reader exists"); }
  });
  reply = await sendMessage({
    type: "gannet-dash-manifest",
    url: "https://cdn.example.test/stream.mpd",
    referrer: "https://site.example.test/watch"
  });
  equal(reply.ok, false, "Rejects streaming manifest exceeding 4 MB");
  equal(reply.error, "manifest too large", "Returns manifest too large for oversized stream");
  equal(cancelled, true, "Cancels reader when byte limit is exceeded");
  equal(released, true, "Releases reader lock in finally on overflow");

  // 5d. Streaming reader decodes multi-chunk UTF-8 text
  let smallReleased = false;
  let smallReads = 0;
  const enc = new TextEncoder();
  const part1 = enc.encode("<MPD>");
  const part2 = enc.encode("</MPD>");
  state.fetchHandler = async () => ({
    ok: true,
    headers: { get: () => null },
    body: {
      getReader: () => ({
        read: async () => {
          smallReads++;
          if (smallReads === 1) return { done: false, value: part1 };
          if (smallReads === 2) return { done: false, value: part2 };
          return { done: true, value: undefined };
        },
        cancel: async () => {},
        releaseLock: () => { smallReleased = true; }
      })
    },
    text: async () => { throw new Error("text() should not be used when reader exists"); }
  });
  reply = await sendMessage({
    type: "gannet-dash-manifest",
    url: "https://cdn.example.test/small-stream.mpd",
    referrer: "https://site.example.test/watch"
  });
  equal(reply.ok, true, "Accepts small streaming manifest");
  equal(reply.text, "<MPD></MPD>", "Decodes concatenated reader chunks");
  equal(smallReleased, true, "Releases reader lock after successful read");
}

console.log(`background-streams: ${checks} checks passed`);
