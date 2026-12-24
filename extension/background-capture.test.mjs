import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const bgSource = readFileSync(join(here, "background.js"), "utf8");

function makeSandbox(options = {}) {
  const localData = Object.assign({}, options.initialLocalStorage || {});
  const sessionData = Object.assign({}, options.initialSessionStorage || {});
  const storageOnChangedListeners = [];
  const runtimeOnMessageListeners = [];
  const runtimeOnConnectListeners = [];
  const nativePorts = [];
  const intervalCallbacks = [];
  const tabMessages = [];
  let nextTimerId = 1;
  const activeIntervals = new Map();
  const activeTimeouts = new Map();

  const state = {
    searchHandler: options.searchHandler || (async () => []),
    nativeHandler: options.nativeHandler || (async () => ({ ok: true })),
    cancelCalls: [],
    downloadCalls: [],
    nativeCalls: [],
    orderLog: [],
    createdListener: null,
    determiningListener: null,
    beforeRequestListeners: [],
    headersReceivedListeners: [],
    localData,
    localSetCalls: [],
    sessionData,
    sessionSetCalls: [],
    storageOnChangedListeners,
    runtimeOnMessageListeners,
    runtimeOnConnectListeners,
    nativePorts,
    intervalCallbacks,
    tabMessages,
    connectNativeCalls: 0,
    tabs: options.tabs || [],
    triggerIntervalTick: () => {
      for (const [, entry] of Array.from(activeIntervals.entries())) {
        if (entry && typeof entry.fn === "function") entry.fn();
      }
    },
    triggerTimeouts: (maxDelay = Infinity) => {
      for (const [id, entry] of Array.from(activeTimeouts.entries())) {
        if (entry && entry.ms <= maxDelay) {
          activeTimeouts.delete(id);
          entry.fn();
        }
      }
    },
    emitStorageChange: (changes, areaName) => {
      for (const fn of storageOnChangedListeners) fn(changes, areaName);
    },
    sendRuntimeMessage: (message, sender = {}) => new Promise((resolve) => {
      let handled = false;
      for (const fn of runtimeOnMessageListeners) {
        const res = fn(message, sender, (reply) => {
          handled = true;
          resolve(reply);
        });
        if (res === true) handled = true;
      }
      if (!handled) resolve(undefined);
    }),
    connectPopupPort: (name = "gannet-popup") => {
      const disconnectListeners = [];
      const posted = [];
      const port = {
        name,
        posted,
        disconnected: false,
        postMessage: (msg) => { posted.push(msg); },
        onMessage: { addListener: () => {} },
        onDisconnect: {
          addListener: (fn) => { disconnectListeners.push(fn); }
        },
        simulateDisconnect: () => {
          port.disconnected = true;
          for (const fn of disconnectListeners) fn();
        }
      };
      for (const fn of runtimeOnConnectListeners) fn(port);
      return port;
    }
  };

  const storage = {
    local: {
      get: async (keys) => {
        if (typeof keys === "string") {
          return Object.prototype.hasOwnProperty.call(localData, keys)
            ? { [keys]: localData[keys] }
            : {};
        }
        if (Array.isArray(keys)) {
          const out = {};
          for (const k of keys) {
            if (Object.prototype.hasOwnProperty.call(localData, k)) out[k] = localData[k];
          }
          return out;
        }
        return Object.assign({}, localData);
      },
      set: async (obj) => {
        state.localSetCalls.push(obj);
        Object.assign(localData, obj);
      }
    }
  };
  if (options.withSessionStorage) {
    storage.session = {
      get: async (keys) => {
        if (typeof keys === "string") {
          return Object.prototype.hasOwnProperty.call(sessionData, keys)
            ? { [keys]: sessionData[keys] }
            : {};
        }
        if (Array.isArray(keys)) {
          const out = {};
          for (const k of keys) {
            if (Object.prototype.hasOwnProperty.call(sessionData, k)) out[k] = sessionData[k];
          }
          return out;
        }
        return Object.assign({}, sessionData);
      },
      set: async (obj) => {
        state.sessionSetCalls.push(obj);
        Object.assign(sessionData, obj);
      }
    };
  }
  if (options.withStorageOnChanged) {
    storage.onChanged = {
      addListener: (fn) => { storageOnChangedListeners.push(fn); }
    };
  }

  const fakeConnectNative = options.connectNative ? (host) => {
    state.connectNativeCalls++;
    const messageListeners = [];
    const disconnectListeners = [];
    const port = {
      host,
      posted: [],
      disconnectCalls: 0,
      postMessage: (msg) => {
        port.posted.push(msg);
        if (typeof options.onNativePost === "function") options.onNativePost(msg, port);
      },
      onMessage: {
        addListener: (fn) => { messageListeners.push(fn); }
      },
      onDisconnect: {
        addListener: (fn) => { disconnectListeners.push(fn); }
      },
      disconnect: () => { port.disconnectCalls++; },
      emitMessage: (reply) => {
        for (const fn of messageListeners) fn(reply);
      },
      emitDisconnect: () => {
        for (const fn of disconnectListeners) fn();
      }
    };
    nativePorts.push(port);
    return port;
  } : undefined;

  const customSetInterval = options.controllableTimers
    ? (fn, ms) => {
        const id = nextTimerId++;
        const entry = { fn, ms };
        activeIntervals.set(id, entry);
        intervalCallbacks.push(entry);
        return id;
      }
    : () => 0;
  const customClearInterval = options.controllableTimers
    ? (id) => { activeIntervals.delete(id); }
    : () => 0;
  const customSetTimeout = options.controllableTimers
    ? (fn, ms) => {
        const id = nextTimerId++;
        activeTimeouts.set(id, { fn, ms });
        return id;
      }
    : setTimeout;
  const customClearTimeout = options.controllableTimers
    ? (id) => { activeTimeouts.delete(id); }
    : clearTimeout;

  const runtime = {
    lastError: null,
    onMessage: { addListener: (fn) => { runtimeOnMessageListeners.push(fn); } },
    onConnect: { addListener: (fn) => { runtimeOnConnectListeners.push(fn); } },
    onInstalled: { addListener: () => {} },
    onStartup: { addListener: () => {} },
    sendMessage: () => {},
    sendNativeMessage: async (host, message) => {
      state.nativeCalls.push({ host, message });
      state.orderLog.push(["native", message && message.type]);
      return state.nativeHandler(host, message);
    },
    getURL: () => "chrome-extension://test/",
    getManifest: () => ({ version: "1.1.0" })
  };
  if (fakeConnectNative) {
    runtime.connectNative = fakeConnectNative;
  }

  const sandbox = {
    URL,
    TextEncoder,
    console,
    setTimeout: customSetTimeout,
    clearTimeout: customClearTimeout,
    Date,
    Math,
    parseInt,
    Number,
    String,
    Set,
    Map,
    Array,
    RegExp,
    Object,
    Promise,
    navigator: { userAgent: "Mozilla/5.0 Test" },
    setInterval: customSetInterval,
    clearInterval: customClearInterval,
    MutationObserver: class { constructor() {} observe() {} disconnect() {} },
    decodeURIComponent,
    encodeURIComponent,
    chrome: {
      runtime,
      storage,
      downloads: {
        search: async (query) => state.searchHandler(query),
        cancel: (id, cb) => {
          state.cancelCalls.push(id);
          state.orderLog.push(["cancel", id]);
          if (cb) cb();
        },
        download: async (opts) => {
          state.downloadCalls.push(opts);
          return 999;
        },
        erase: async () => {},
        onCreated: {
          addListener: (fn) => { state.createdListener = fn; }
        },
        onDeterminingFilename: {
          addListener: (fn) => { state.determiningListener = fn; }
        },
        onChanged: { addListener: () => {} }
      },
      contextMenus: {
        removeAll: (cb) => cb && cb(),
        create: () => {},
        onClicked: { addListener: () => {} }
      },
      webRequest: {
        onBeforeRequest: {
          addListener: (fn) => { state.beforeRequestListeners.push(fn); }
        },
        onHeadersReceived: {
          addListener: (fn) => { state.headersReceivedListeners.push(fn); }
        },
        onCompleted: { addListener: () => {} },
        onErrorOccurred: { addListener: () => {} }
      },
      action: {
        setBadgeText: async () => {},
        setBadgeBackgroundColor: async () => {},
        onClicked: { addListener: () => {} }
      },
      tabs: {
        query: async () => state.tabs,
        sendMessage: async (tabId, message) => {
          state.tabMessages.push({ tabId, message });
        },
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
  return { sandbox, state };
}

const { sandbox, state } = makeSandbox();
const { settleOpaqueDownload, isCapturableUrl } = sandbox;

let checks = 0;
function equal(actual, expected, desc) {
  assert.equal(actual, expected, desc);
  checks++;
}
function plain(value) {
  return JSON.parse(JSON.stringify(value));
}

// 1. settleOpaqueDownload resolves once search returns PDF mime + filename
{
  let pollCount = 0;
  const opaqueItem = {
    id: 101,
    url: "https://arxiv.org/pdf/2405.17238",
    mime: "",
    filename: "2405.17238"
  };
  const settledPdfItem = {
    id: 101,
    url: "https://arxiv.org/pdf/2405.17238",
    mime: "application/pdf",
    filename: "C:\\dl\\2405.17238v3.pdf"
  };
  state.searchHandler = async () => {
    pollCount++;
    return pollCount <= 2 ? [opaqueItem] : [settledPdfItem];
  };

  const result = await settleOpaqueDownload(opaqueItem);
  equal(pollCount, 3, "Polls until the third search returns a settled PDF item");
  equal(result.mime, "application/pdf", "Resolved item carries application/pdf mime");
  equal(result.filename, "C:\\dl\\2405.17238v3.pdf", "Resolved item carries settled PDF filename");
}

// 2. settleOpaqueDownload exhausts all 20 polls and returns the last opaque item
{
  let pollCount = 0;
  const opaqueItem = {
    id: 102,
    url: "https://arxiv.org/pdf/2405.17238",
    mime: "",
    filename: "2405.17238"
  };
  state.searchHandler = async () => {
    pollCount++;
    return [opaqueItem];
  };

  const result = await settleOpaqueDownload(opaqueItem);
  equal(pollCount, 20, "Exhausts all 20 settle polls when item stays opaque");
  equal(result.mime, "", "Returns the last opaque item mime after exhausting polls");
  equal(result.filename, "2405.17238", "Returns the last opaque item filename after exhausting polls");
}

// 3. isCapturableUrl with default rules
equal(
  isCapturableUrl("https://arxiv.org/pdf/2405.17238", "application/pdf", "2405.17238v3.pdf"),
  true,
  "Accepts settled arXiv PDF download with application/pdf and .pdf filename"
);
equal(
  isCapturableUrl("https://arxiv.org/pdf/2405.17238", "", "2405.17238"),
  false,
  "Rejects unsettled extensionless arXiv download with empty mime"
);

// 4. onDeterminingFilename settles opaque arXiv item, sends capture, and cancels after ok
{
  assert.equal(typeof state.determiningListener, "function", "Registers onDeterminingFilename listener");
  checks++;

  let pollCount = 0;
  const opaqueItem = {
    id: 103,
    url: "https://arxiv.org/pdf/2405.17238",
    mime: "",
    filename: "2405.17238",
    tabId: 7,
    startTime: "2026-12-10T00:00:00.000Z"
  };
  const settledPdfItem = {
    ...opaqueItem,
    mime: "application/pdf",
    filename: "C:\\dl\\2405.17238v3.pdf"
  };
  state.searchHandler = async () => {
    pollCount++;
    return pollCount <= 1 ? [opaqueItem] : [settledPdfItem];
  };

  state.nativeCalls.length = 0;
  state.cancelCalls.length = 0;
  let suggestCalls = 0;

  const held = state.determiningListener(opaqueItem, () => {
    suggestCalls++;
  });
  equal(held, true, "Holds onDeterminingFilename asynchronously for HTTP download");

  // Wait for settle polling + native capture + cancel
  const deadline = Date.now() + 3000;
  while (state.cancelCalls.length === 0 && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, 50));
  }

  const captureCall = state.nativeCalls.find((c) => c.message && c.message.type === "CaptureDownloadRequest");
  assert.ok(captureCall, "Sends CaptureDownloadRequest after settling opaque item");
  checks++;
  equal(captureCall.message.payload.name, "2405.17238v3.pdf", "Uses settled PDF filename in capture request");
  equal(captureCall.message.payload.mime, "application/pdf", "Uses settled PDF mime in capture request");
  equal(captureCall.message.payload.kind, "doc", "Classifies settled PDF as doc");
  assert.deepEqual(state.cancelCalls, [103], "Cancels browser download only after native host accepts");
  checks++;
  equal(suggestCalls, 0, "Does not call suggest when takeover succeeds");
}

// 5. ProvisionalCancelBeforeHostAck
{
  assert.equal(typeof state.createdListener, "function", "Registers onCreated listener");
  checks++;

  state.nativeHandler = async () => ({ ok: true });
  await sandbox.getCaptureRules();

  state.cancelCalls.length = 0;
  state.downloadCalls.length = 0;
  state.nativeCalls.length = 0;
  state.orderLog.length = 0;

  let resolveCapture;
  const captureStarted = new Promise((resolve) => {
    state.nativeHandler = async (_host, message) => {
      if (message && message.type === "CaptureDownloadRequest") {
        resolve();
        return new Promise((res) => { resolveCapture = res; });
      }
      return { ok: true };
    };
  });

  state.createdListener({
    id: 201,
    state: "in_progress",
    startTime: new Date().toISOString(),
    url: "https://arxiv.org/pdf/2405.17238",
    finalUrl: "https://arxiv.org/pdf/2405.17238",
    mime: "application/pdf",
    filename: "2405.17238v3.pdf",
    tabId: 1
  });

  const deadline = Date.now() + 1000;
  while (state.cancelCalls.length === 0 && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, 10));
  }
  await Promise.race([
    captureStarted,
    new Promise((_, reject) => setTimeout(() => reject(new Error("Timed out waiting for CaptureDownloadRequest")), 1000))
  ]);

  equal(state.cancelCalls.includes(201), true, "Provisionally cancels download before capture native ack resolves");
  const cancelIdx = state.orderLog.findIndex(([kind, arg]) => kind === "cancel" && arg === 201);
  const nativeIdx = state.orderLog.findIndex(([kind, arg]) => kind === "native" && arg === "CaptureDownloadRequest");
  assert.ok(cancelIdx >= 0 && nativeIdx > cancelIdx, "Records cancel before CaptureDownloadRequest in order log");
  checks++;

  resolveCapture({ ok: true });
  await new Promise((resolve) => setTimeout(resolve, 30));
  equal(state.downloadCalls.length, 0, "Does not restart browser download when host accepts");
}

// 6. HostRejectRestartsBrowserDownload
{
  state.cancelCalls.length = 0;
  state.downloadCalls.length = 0;
  state.nativeCalls.length = 0;
  state.orderLog.length = 0;
  state.nativeHandler = async (_host, message) => {
    if (message && message.type === "CaptureDownloadRequest") {
      return { ok: false, error: "rejected" };
    }
    return { ok: true };
  };

  state.createdListener({
    id: 202,
    state: "in_progress",
    startTime: new Date().toISOString(),
    url: "https://arxiv.org/pdf/2405.17238",
    finalUrl: "https://arxiv.org/pdf/2405.17238",
    mime: "application/pdf",
    filename: "2405.17238v3.pdf",
    tabId: 1
  });

  const deadline = Date.now() + 1000;
  while (state.downloadCalls.length === 0 && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, 10));
  }

  assert.deepEqual(state.cancelCalls, [202], "Cancels download provisionally before host rejects");
  checks++;
  equal(state.downloadCalls.length, 1, "Restarts browser download once after host reject");
  equal(state.downloadCalls[0].url, "https://arxiv.org/pdf/2405.17238", "Restarted download preserves URL");
  assert.ok(state.downloadCalls[0].filename.includes("2405.17238v3.pdf"), "Restarted download preserves filename");
  checks++;
}

// 7. FreshItemDecisionDoesNotAwaitSeed
{
  let seedSearchCalled = false;
  const freshItem = {
    id: 301,
    state: "in_progress",
    startTime: new Date().toISOString(),
    url: "https://arxiv.org/pdf/2405.17238",
    finalUrl: "https://arxiv.org/pdf/2405.17238",
    mime: "application/pdf",
    filename: "2405.17238v3.pdf",
    tabId: 1
  };
  const { state: freshState } = makeSandbox({
    withSessionStorage: true,
    searchHandler: (query) => {
      if (!query || query.id == null) {
        seedSearchCalled = true;
        return new Promise(() => {});
      }
      return Promise.resolve([freshItem]);
    }
  });

  await new Promise((resolve) => setTimeout(resolve, 20));
  equal(seedSearchCalled, true, "Startup seed invokes chrome.downloads.search({}) and remains pending");

  freshState.createdListener(freshItem);

  const deadline = Date.now() + 2000;
  while (freshState.cancelCalls.length === 0 && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, 10));
  }

  assert.deepEqual(freshState.cancelCalls, [301], "Cancels fresh item without awaiting pending startup seed");
  checks++;
}

// 8. WebRequest media classification: thumbnail false positive, JSON attachment, and controls
{
  const { sandbox: wrSandbox, state: wrState } = makeSandbox();
  equal(wrState.beforeRequestListeners.length >= 1, true, "Registers onBeforeRequest listener");
  equal(wrState.headersReceivedListeners.length >= 2, true, "Registers media and attachment onHeadersReceived listeners");
  const [onBeforeReq] = wrState.beforeRequestListeners;
  const [mediaHeadersListener, attachmentHeadersListener] = wrState.headersReceivedListeners;

  // A. Thumbnail URL with .webm/ directory and .jpg final segment served as image/jpeg
  const thumbUrl = "https://thumb.example.com/wikipedia/commons/thumb/1/11/Sample_Video.webm/960px--Sample_Video.webm.jpg";
  onBeforeReq({
    tabId: 10,
    type: "image",
    url: thumbUrl,
    initiator: "https://example.com"
  });
  mediaHeadersListener({
    tabId: 10,
    statusCode: 200,
    url: thumbUrl,
    initiator: "https://example.com",
    responseHeaders: [
      { name: "Content-Type", value: "image/jpeg" },
      { name: "Content-Length", value: "120000" }
    ]
  });
  equal(wrSandbox.getStreamsForTab(10, "https://example.com/page").length, 0, "Thumbnail .webm/ directory .jpg URL is not recorded as a stream");

  // B. JSON attachment response is NOT recorded as a media stream, while attachmentNoted(url) is true
  const jsonAttachUrl = "https://accounts.example.com/gsi/status?client_id=test";
  mediaHeadersListener({
    tabId: 11,
    statusCode: 200,
    url: jsonAttachUrl,
    initiator: "https://example.com",
    responseHeaders: [
      { name: "content-type", value: "application/json; charset=utf-8" },
      { name: "content-disposition", value: 'attachment; filename="json.txt"' },
      { name: "content-length", value: "128" }
    ]
  });
  attachmentHeadersListener({
    tabId: 11,
    statusCode: 200,
    url: jsonAttachUrl,
    initiator: "https://example.com",
    responseHeaders: [
      { name: "content-type", value: "application/json; charset=utf-8" },
      { name: "content-disposition", value: 'attachment; filename="json.txt"' }
    ]
  });
  equal(wrSandbox.getStreamsForTab(11, "https://example.com/page").length, 0, "JSON attachment response is not recorded as a media stream");
  equal(wrSandbox.attachmentNoted(jsonAttachUrl), true, "Attachment listener still notes attachment URL for downloads.onCreated");

  // C. Controls: valid video, query-param filename, program.exe, .m3u8, and .m4s fragment skipping
  const videoUrl = "https://cdn.example.com/movie.mp4";
  const videoTokenUrl = "https://cdn.example.com/movie-token.mp4?token=1";
  const queryVideoUrl = "https://cdn.example.com/dl?filename=clip.mp4&token=1";
  const exeUrl = "https://cdn.example.com/program.exe";
  const hlsUrl = "https://cdn.example.com/master.m3u8";
  const m4sUrl = "https://cdn.example.com/seg-1.m4s";

  onBeforeReq({ tabId: 12, type: "media", url: videoUrl, initiator: "https://example.com" });
  onBeforeReq({ tabId: 12, type: "media", url: videoTokenUrl, initiator: "https://example.com" });
  onBeforeReq({ tabId: 12, type: "media", url: queryVideoUrl, initiator: "https://example.com" });
  onBeforeReq({ tabId: 12, type: "other", url: exeUrl, initiator: "https://example.com" });
  onBeforeReq({ tabId: 12, type: "xmlhttprequest", url: hlsUrl, initiator: "https://example.com" });
  onBeforeReq({ tabId: 12, type: "xmlhttprequest", url: m4sUrl, initiator: "https://example.com" });

  const tab12 = wrSandbox.getStreamsForTab(12, "https://example.com/watch");
  const findByUrl = (u) => tab12.find((item) => item.url === u);
  equal(findByUrl(videoUrl)?.kind, "video", "Records movie.mp4 as video");
  equal(findByUrl("https://cdn.example.com/movie-token.mp4?token=1")?.kind, "video", "Records movie-token.mp4?token=1 as video");
  equal(findByUrl(queryVideoUrl)?.kind, "video", "Records ?filename=clip.mp4 as video");
  equal(findByUrl(exeUrl)?.kind, "file", "Records program.exe as kind file");
  equal(findByUrl(hlsUrl)?.stream, "hls", "Records .m3u8 as hls stream");
  equal(findByUrl(hlsUrl)?.kind, "stream", "Records .m3u8 with kind stream");
  equal(findByUrl(m4sUrl), undefined, "Skips .m4s fragment");

  // Also ensure non-media MIME blocks URL-extension fallback in observeManifestResponse
  const spoofedMp4Url = "https://cdn.example.com/fake.mp4";
  mediaHeadersListener({
    tabId: 13,
    statusCode: 200,
    url: spoofedMp4Url,
    initiator: "https://example.com",
    responseHeaders: [
      { name: "content-type", value: "image/jpeg" },
      { name: "content-length", value: "90000" }
    ]
  });
  equal(wrSandbox.getStreamsForTab(13, "https://example.com/page").length, 0, "Skips URL-extension fallback when content-type is image/jpeg");
}

// 9. Popup poller: no-launch invariant
{
  const { state: pState } = makeSandbox({
    connectNative: true,
    controllableTimers: true,
    withSessionStorage: true,
    initialLocalStorage: {
      captureRules: {
        fileTypes: ["pdf"],
        excludedSites: ["blocked.example.com"],
        excludedAddresses: [],
        fetchedAt: Date.now()
      }
    }
  });
  pState.nativeCalls.length = 0;

  const popup = pState.connectPopupPort("gannet-popup");
  equal(pState.nativePorts.length, 1, "No-launch: opening popup connects one native port");
  const np = pState.nativePorts[0];
  np.emitMessage({ ok: true, connected: false, reqId: np.posted[0].reqId });

  pState.triggerIntervalTick();
  np.emitMessage({ ok: true, connected: false, reqId: np.posted[1].reqId });
  pState.triggerIntervalTick();

  equal(np.posted.length, 3, "No-launch: polls across ticks");
  equal(np.posted.every((m) => m.type === "gannet-status"), true, "No-launch: posts only gannet-status on native port");
  equal(np.posted.some((m) => m.type === "gannet-show"), false, "No-launch: never posts gannet-show on native port");
  equal(pState.nativeCalls.some((c) => c.message && c.message.type === "gannet-show"), false, "No-launch: polling never sends gannet-show via sendNativeMessage");

  const popupStateReply = await pState.sendRuntimeMessage({ type: "gannet-popup-state", tabId: 1, url: "https://example.com" });
  equal(popupStateReply.ok, true, "gannet-popup-state succeeds");
  assert.deepEqual(plain(popupStateReply.excludedSites), ["blocked.example.com"], "gannet-popup-state includes additive excludedSites");
  checks++;
  assert.deepEqual(plain(popupStateReply.sessionBrowserSites), [], "gannet-popup-state includes additive sessionBrowserSites");
  checks++;
  equal(pState.nativeCalls.some((c) => c.message && c.message.type === "gannet-show"), false, "gannet-popup-state never sends gannet-show");
  equal(pState.nativeCalls.some((c) => c.message && c.message.type === "gannet-status"), false, "gannet-popup-state reuses recent cached poll status");

  const showReply = await pState.sendRuntimeMessage({ type: "gannet-show-app" });
  equal(showReply.ok, true, "gannet-show-app still succeeds");
  equal(pState.nativeCalls.filter((c) => c.message && c.message.type === "gannet-show").length, 1, "gannet-show-app sends gannet-show via sendNativeMessage");

  popup.simulateDisconnect();
}

// 10. Popup poller: one reused connection + one request in flight + safety timeout
{
  const { state: pState } = makeSandbox({
    connectNative: true,
    controllableTimers: true
  });
  const popup = pState.connectPopupPort("gannet-popup");
  equal(pState.connectNativeCalls, 1, "Reused port: connectNative called once on open");
  const np = pState.nativePorts[0];
  equal(np.posted.length, 1, "Reused port: sends first gannet-status immediately");
  const firstReqId = np.posted[0].reqId;

  // Tick while first request is still pending -> must not send second request
  pState.triggerIntervalTick();
  equal(np.posted.length, 1, "In-flight guard: does not post second request while first pending");

  // Reply arrives -> next tick posts on the SAME native port
  np.emitMessage({ ok: true, connected: true, reqId: firstReqId });
  pState.triggerIntervalTick();
  equal(pState.connectNativeCalls, 1, "Reused port: connectNative still called only once across ticks");
  equal(np.posted.length, 2, "Reused port: posts next status on same port after reply");

  // Safety timeout clears in-flight so next tick retries on the SAME native port
  const secondReqId = np.posted[1].reqId;
  pState.triggerIntervalTick();
  equal(np.posted.length, 2, "In-flight guard: blocks third post before timeout or reply");
  pState.triggerTimeouts(900);
  pState.triggerIntervalTick();
  equal(pState.connectNativeCalls, 1, "Timeout retry reuses the same native port");
  equal(np.posted.length, 3, "Timeout retry posts a new gannet-status");
  assert.notEqual(np.posted[2].reqId, secondReqId, "Timeout retry uses a fresh reqId");
  checks++;

  popup.simulateDisconnect();
}

// 11. Popup poller: popup close stops polling, disconnects native port, ignores late replies
{
  const { state: pState } = makeSandbox({
    connectNative: true,
    controllableTimers: true
  });
  const popup = pState.connectPopupPort("gannet-popup");
  const np = pState.nativePorts[0];
  const pendingReqId = np.posted[0].reqId;
  const postedCountBeforeClose = popup.posted.length;

  popup.simulateDisconnect();
  equal(np.disconnectCalls, 1, "Popup close disconnects the native port");

  pState.triggerIntervalTick();
  equal(np.posted.length, 1, "Popup close stops further polls");

  np.emitMessage({ ok: true, connected: true, totalSpeedBytesPerSec: 1234, activeCount: 1, reqId: pendingReqId });
  equal(popup.posted.length, postedCountBeforeClose, "Late native reply after popup close is ignored");
}

// 12. Popup poller: status normalization (capabilities, legacyApp, offline, invalid reqId)
{
  const { state: pState } = makeSandbox({
    connectNative: true,
    controllableTimers: true
  });
  const popup = pState.connectPopupPort("gannet-popup");
  const np = pState.nativePorts[0];

  // Mismatched reqId ignored
  np.emitMessage({
    ok: true,
    connected: true,
    totalSpeedBytesPerSec: 9999,
    activeCount: 5,
    capabilities: { liveSpeed: true },
    reqId: "wrong-id"
  });
  equal(popup.posted.length, 0, "Mismatched reqId reply is ignored");

  // Valid connected reply with capabilities (including invalid keys stripped and 32-key cap)
  const manyCaps = { liveSpeed: true, "bad-key": true, nonBool: "yes" };
  for (let i = 0; i < 40; i++) manyCaps["cap" + i] = i % 2 === 0;
  np.emitMessage({
    ok: true,
    connected: true,
    totalSpeedBytesPerSec: 2048,
    activeCount: 3,
    capabilities: manyCaps,
    reqId: np.posted[0].reqId
  });
  equal(popup.posted.length, 1, "Connected reply broadcasts status update");
  equal(popup.posted[0].type, "gannet-status-update", "Status message uses gannet-status-update type");
  equal(popup.posted[0].status.connected, true, "Status connected is true");
  equal(popup.posted[0].status.totalSpeedBytesPerSec, 2048, "Status preserves integer speed");
  equal(popup.posted[0].status.activeCount, 3, "Status preserves integer activeCount");
  equal(popup.posted[0].status.capabilities.liveSpeed, true, "Status preserves valid boolean capability");
  equal(popup.posted[0].status.capabilities["bad-key"], undefined, "Status strips non-alphanumeric capability key");
  equal(popup.posted[0].status.capabilities.nonBool, undefined, "Status strips non-boolean capability value");
  equal(Object.keys(popup.posted[0].status.capabilities).length, 32, "Status caps capabilities at 32 entries");
  equal(popup.posted[0].status.legacyApp, false, "Status marks legacyApp false when capabilities object present");

  // Legacy app: connected true without capabilities
  pState.triggerIntervalTick();
  np.emitMessage({
    ok: true,
    connected: true,
    totalSpeedBytesPerSec: -5,
    activeCount: 1.5,
    reqId: np.posted[1].reqId
  });
  equal(popup.posted[1].status.connected, true, "Legacy connected reply keeps connected true");
  equal(popup.posted[1].status.capabilities, null, "Legacy reply sets capabilities to null");
  equal(popup.posted[1].status.legacyApp, true, "Legacy reply sets legacyApp true");
  equal(popup.posted[1].status.totalSpeedBytesPerSec, null, "Negative speed normalizes to null");
  equal(popup.posted[1].status.activeCount, null, "Non-integer activeCount normalizes to null");

  // Native disconnect broadcasts offline status
  np.emitDisconnect();
  assert.deepEqual(plain(popup.posted[2].status), {
    ok: true,
    connected: false,
    totalSpeedBytesPerSec: null,
    activeCount: null,
    capabilities: null,
    legacyApp: false
  }, "Native disconnect broadcasts offline normalized status");
  checks++;

  // Next tick reconnects a new native port after disconnect
  pState.triggerIntervalTick();
  equal(pState.connectNativeCalls, 2, "Reconnects native port on next tick after disconnect");
  const np2 = pState.nativePorts[1];
  np2.emitMessage({ ok: false, connected: true, reqId: np2.posted[0].reqId });
  assert.deepEqual(plain(popup.posted[3].status), {
    ok: true,
    connected: false,
    totalSpeedBytesPerSec: null,
    activeCount: null,
    capabilities: null,
    legacyApp: false
  }, "ok:false reply normalizes to offline status");
  checks++;

  popup.simulateDisconnect();
}

// 13. Session override & gannet-site-rule proxy
{
  const { sandbox: sBox, state: sState } = makeSandbox({
    withSessionStorage: true,
    withStorageOnChanged: true,
    tabs: [{ id: 1 }, { id: 2 }],
    initialLocalStorage: {
      captureRules: {
        fileTypes: ["pdf", "zip"],
        excludedSites: [],
        excludedAddresses: [],
        sessionBrowserSites: ["injected.example.com"],
        fetchedAt: Date.now()
      }
    }
  });

  // normalizeSiteHostname valid & invalid cases
  equal(sBox.normalizeSiteHostname("  EXAMPLE.COM. "), "example.com", "Normalizes case, whitespace, and one trailing dot");
  equal(sBox.normalizeSiteHostname("sub-1.example.com"), "sub-1.example.com", "Accepts subdomain with inner hyphen and digit");
  equal(sBox.normalizeSiteHostname(""), "", "Rejects empty hostname");
  equal(sBox.normalizeSiteHostname(null), "", "Rejects null hostname");
  equal(sBox.normalizeSiteHostname("https://example.com"), "", "Rejects scheme/colon/slash");
  equal(sBox.normalizeSiteHostname("example.com/path"), "", "Rejects path slash");
  equal(sBox.normalizeSiteHostname("example.com:8080"), "", "Rejects port colon");
  equal(sBox.normalizeSiteHostname("user@example.com"), "", "Rejects @");
  equal(sBox.normalizeSiteHostname("example.com?a=1"), "", "Rejects ?");
  equal(sBox.normalizeSiteHostname("example.com#h"), "", "Rejects #");
  equal(sBox.normalizeSiteHostname("example%20.com"), "", "Rejects %");
  equal(sBox.normalizeSiteHostname("bad host.com"), "", "Rejects internal whitespace");
  equal(sBox.normalizeSiteHostname("caf\u00e9.com"), "", "Rejects non-ASCII hostname");
  equal(sBox.normalizeSiteHostname("-bad.example.com"), "", "Rejects leading hyphen");
  equal(sBox.normalizeSiteHostname("bad-.example.com"), "", "Rejects trailing hyphen");
  equal(sBox.normalizeSiteHostname("example.com.."), "", "Rejects double trailing dot");
  equal(sBox.normalizeSiteHostname("a".repeat(64) + ".com"), "", "Rejects label longer than 63 chars");
  equal(sBox.normalizeSiteHostname(("a.".repeat(127)) + "com"), "", "Rejects hostname longer than 253 chars");

  // normalizeCaptureRules ignores persisted local sessionBrowserSites
  const loadedRules = await sBox.ensureCaptureRules();
  assert.deepEqual(plain(loadedRules.sessionBrowserSites), [], "ensureCaptureRules ignores local storage sessionBrowserSites");
  checks++;

  // rules.sessionBrowserSites excludes host and subdomain from isCapturableUrl
  equal(sBox.isCapturableUrl("https://cdn.temp.example.com/file.pdf", "application/pdf", "file.pdf", {
    types: new Set(["pdf"]),
    excludedSites: [],
    excludedAddresses: [],
    sessionBrowserSites: ["temp.example.com"]
  }), false, "sessionBrowserSites excludes matching subdomain");
  equal(sBox.isCapturableUrl("https://nottemp.example.com/file.pdf", "application/pdf", "file.pdf", {
    types: new Set(["pdf"]),
    excludedSites: [],
    excludedAddresses: [],
    sessionBrowserSites: ["temp.example.com"]
  }), true, "sessionBrowserSites uses boundary host matching");

  // Invalid payloads rejected
  const badSite = await sState.sendRuntimeMessage({ type: "gannet-site-rule", site: "https://evil.com/x", decision: "always-browser" });
  equal(badSite.ok, false, "Rejects invalid site hostname");
  equal(badSite.error, "ERR_INVALID_PAYLOAD", "Returns ERR_INVALID_PAYLOAD for bad site");
  const badDecision = await sState.sendRuntimeMessage({ type: "gannet-site-rule", site: "example.com", decision: "maybe" });
  equal(badDecision.ok, false, "Rejects invalid decision");
  equal(badDecision.error, "ERR_INVALID_PAYLOAD", "Returns ERR_INVALID_PAYLOAD for bad decision");

  // browser-until-restart writes session storage, no host call, never local storage, broadcasts
  sState.nativeCalls.length = 0;
  sState.localSetCalls.length = 0;
  const sessionReply = await sState.sendRuntimeMessage({
    type: "gannet-site-rule",
    site: "Docs.Example.COM.",
    decision: "browser-until-restart"
  });
  assert.deepEqual(plain(sessionReply), {
    ok: true,
    connected: true,
    mode: "browser-until-restart",
    blocked: false,
    sessionOverride: true
  }, "browser-until-restart returns ok with sessionOverride true");
  checks++;
  equal(sState.nativeCalls.length, 0, "browser-until-restart makes no host call");
  equal(sState.sessionData.siteBrowserUntilRestart["docs.example.com"], true, "Writes host to chrome.storage.session");
  equal(sState.localSetCalls.length, 0, "Never writes session override to chrome.storage.local");
  equal(sState.tabMessages.filter((m) => m.message.type === "gannet-session-sites-changed").length, 2, "Broadcasts session override change to tabs");

  // Host offline on always-browser leaves session override unchanged
  sState.nativeHandler = async () => { throw new Error("offline"); };
  const offlineRule = await sState.sendRuntimeMessage({
    type: "gannet-site-rule",
    site: "docs.example.com",
    decision: "always-browser"
  });
  equal(offlineRule.ok, false, "Host offline always-browser replies ok false");
  equal(offlineRule.connected, false, "Host offline always-browser replies connected false");
  equal(sState.sessionData.siteBrowserUntilRestart["docs.example.com"], true, "Host offline leaves session override unchanged");

  // Host ERR_UNSUPPORTED_MESSAGE_TYPE -> unsupported true, session unchanged
  sState.nativeHandler = async () => ({ ok: false, error: "ERR_UNSUPPORTED_MESSAGE_TYPE" });
  const unsupportedRule = await sState.sendRuntimeMessage({
    type: "gannet-site-rule",
    site: "docs.example.com",
    decision: "always-browser"
  });
  equal(unsupportedRule.ok, false, "Unsupported host replies ok false");
  equal(unsupportedRule.unsupported, true, "Unsupported host sets unsupported true");
  equal(unsupportedRule.error, "ERR_UNSUPPORTED_MESSAGE_TYPE", "Unsupported host forwards error code");
  equal(sState.sessionData.siteBrowserUntilRestart["docs.example.com"], true, "Unsupported host leaves session override unchanged");

  // Host ok on always-browser sends rule: "block" and clears session override
  sState.nativeCalls.length = 0;
  sState.nativeHandler = async () => ({ ok: true });
  const blockRule = await sState.sendRuntimeMessage({
    type: "gannet-site-rule",
    site: "docs.example.com",
    decision: "always-browser"
  });
  assert.deepEqual(plain(blockRule), {
    ok: true,
    connected: true,
    mode: "always-browser",
    blocked: true,
    sessionOverride: false
  }, "always-browser success returns blocked true and sessionOverride false");
  checks++;
  assert.deepEqual(plain(sState.nativeCalls[0].message), {
    type: "gannet-site-rule",
    site: "docs.example.com",
    rule: "block"
  }, "always-browser sends rule block to host");
  checks++;
  equal(sState.sessionData.siteBrowserUntilRestart["docs.example.com"], undefined, "always-browser clears session override when host ok");

  // Host ok on use-gannet sends rule: "allow"
  await sBox.setSessionBrowserSite("docs.example.com", true);
  sState.nativeCalls.length = 0;
  const allowRule = await sState.sendRuntimeMessage({
    type: "gannet-site-rule",
    site: "docs.example.com",
    decision: "use-gannet"
  });
  assert.deepEqual(plain(allowRule), {
    ok: true,
    connected: true,
    mode: "use-gannet",
    blocked: false,
    sessionOverride: false
  }, "use-gannet success returns blocked false and sessionOverride false");
  checks++;
  assert.deepEqual(plain(sState.nativeCalls[0].message), {
    type: "gannet-site-rule",
    site: "docs.example.com",
    rule: "allow"
  }, "use-gannet sends rule allow to host");
  checks++;
  equal(sState.sessionData.siteBrowserUntilRestart["docs.example.com"], undefined, "use-gannet clears session override when host ok");

  // storage.onChanged refreshes session cache and broadcasts
  sState.tabMessages.length = 0;
  sState.emitStorageChange({
    siteBrowserUntilRestart: { newValue: { "changed.example.com": true, "bad host": true } }
  }, "session");
  await new Promise((resolve) => setTimeout(resolve, 10));
  assert.deepEqual(plain(sBox.peekSessionBrowserSites()), ["changed.example.com"], "onChanged filters invalid keys and refreshes cache");
  checks++;
  equal(sState.tabMessages.filter((m) => m.message.type === "gannet-session-sites-changed").length, 2, "onChanged broadcasts updated sites");

  // getCaptureRules local storage payload never includes sessionBrowserSites
  const rulesObj = await sBox.ensureCaptureRules();
  rulesObj.fetchedAt = 0;
  sState.localSetCalls.length = 0;
  sState.nativeHandler = async (_host, msg) => (msg && msg.type === "gannet-config"
    ? { ok: true, fileTypes: ["pdf"], excludedSites: ["app.example.com"], excludedAddresses: [] }
    : { ok: true });
  const refreshed = await sBox.getCaptureRules();
  assert.deepEqual(plain(refreshed.sessionBrowserSites), ["changed.example.com"], "Host refresh preserves sessionBrowserSites");
  checks++;
  const persistedRulesCall = sState.localSetCalls.find((c) => c.captureRules);
  assert.ok(persistedRulesCall, "Host refresh persists captureRules to local storage");
  checks++;
  equal(Object.prototype.hasOwnProperty.call(persistedRulesCall.captureRules, "sessionBrowserSites"), false, "Persisted captureRules excludes sessionBrowserSites");
}

// 14. Session override fallback when chrome.storage.session is absent
{
  const { sandbox: mBox } = makeSandbox({ withSessionStorage: false });
  await mBox.setSessionBrowserSite("mem.example.com", true);
  const rules = await mBox.ensureCaptureRules();
  assert.deepEqual(plain(rules.sessionBrowserSites), ["mem.example.com"], "In-memory fallback retains session site when storage.session missing");
  checks++;
  equal(mBox.isCapturableUrl("https://mem.example.com/a.pdf", "application/pdf", "a.pdf", rules), false, "In-memory fallback excludes site from capture");
}

// 15. Browser-kept downloads tracker
{
  const nowIso = () => new Date().toISOString();
  const { sandbox: kBox, state: kState } = makeSandbox({
    withSessionStorage: true,
    initialLocalStorage: {
      capturePaused: false,
      captureRules: {
        fileTypes: ["pdf", "zip"],
        excludedSites: ["excluded.example.com"],
        excludedAddresses: [],
        fetchedAt: Date.now()
      }
    }
  });
  await kBox.ensureCaptureRules();
  await kBox.setSessionBrowserSite("session.example.com", true);

  // Excluded site -> site-rule
  await kBox.onBrowserDownload({
    id: 1,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://excluded.example.com/report.pdf?token=secret",
    mime: "application/pdf",
    filename: "C:\\Users\\test\\report.pdf",
    tabId: 1
  });
  // Session override -> site-rule
  await kBox.onBrowserDownload({
    id: 2,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://session.example.com/archive.zip?token=secret",
    mime: "application/zip",
    filename: "C:\\Users\\test\\archive.zip",
    tabId: 1
  });
  // Non-capturable type on excluded site -> NOT recorded
  await kBox.onBrowserDownload({
    id: 3,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://excluded.example.com/page.html",
    mime: "text/html",
    filename: "page.html",
    tabId: 1
  });
  // Incognito download on excluded site -> NOT recorded
  await kBox.onBrowserDownload({
    id: 4,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://excluded.example.com/private.pdf",
    mime: "application/pdf",
    filename: "private.pdf",
    incognito: true,
    tabId: 1
  });
  // Fallback-marked URL -> force-browser
  await kState.sendRuntimeMessage({ type: "gannet-fallback", url: "https://ok.example.com/alt.pdf" }, { tab: { id: 5 } });
  await kBox.onBrowserDownload({
    id: 5,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://ok.example.com/alt.pdf",
    mime: "application/pdf",
    filename: "alt.pdf",
    tabId: 9
  });
  // Fallback-marked tab -> force-browser
  await kBox.onBrowserDownload({
    id: 6,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://ok.example.com/tabfb.pdf",
    mime: "application/pdf",
    filename: "tabfb.pdf",
    tabId: 5
  });
  // Handoff-failed -> offline
  kState.nativeHandler = async (_host, msg) => (msg && msg.type === "CaptureDownloadRequest" ? { ok: false, error: "offline" } : { ok: true });
  await kBox.onBrowserDownload({
    id: 7,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://ok.example.com/offline.pdf",
    mime: "application/pdf",
    filename: "offline.pdf",
    tabId: 11
  });
  // Accepted capture -> NOT recorded
  kState.nativeHandler = async () => ({ ok: true });
  await kBox.onBrowserDownload({
    id: 8,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://ok.example.com/accepted.pdf",
    mime: "application/pdf",
    filename: "accepted.pdf",
    tabId: 12
  });
  // Paused downloadable item -> paused; paused non-capturable -> NOT recorded
  await kBox.setCapturePaused(true);
  await kBox.onBrowserDownload({
    id: 9,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://ok.example.com/paused.pdf",
    mime: "application/pdf",
    filename: "paused.pdf",
    tabId: 13
  });
  await kBox.onBrowserDownload({
    id: 10,
    state: "in_progress",
    startTime: nowIso(),
    url: "https://ok.example.com/index.html",
    mime: "text/html",
    filename: "index.html",
    tabId: 13
  });

  const keptReply = await kState.sendRuntimeMessage({ type: "gannet-browser-kept" });
  equal(keptReply.ok, true, "gannet-browser-kept replies ok true");
  const rows = plain(keptReply.items);
  assert.deepEqual(rows.map((r) => [r.id, r.name, r.reason]), [
    [9, "paused.pdf", "paused"],
    [7, "offline.pdf", "offline"],
    [6, "tabfb.pdf", "force-browser"],
    [5, "alt.pdf", "force-browser"],
    [2, "archive.zip", "site-rule"],
    [1, "report.pdf", "site-rule"]
  ], "Tracks only intentionally browser-kept downloads newest first with exact reasons");
  checks++;
  for (const row of rows) {
    assert.deepEqual(Object.keys(row).sort(), ["id", "name", "reason"], "Each entry has only id, name, reason");
    checks++;
  }

  // Dedupe + cap 50 + name truncation
  await kBox.recordBrowserKeptDownload({ id: 9, url: "https://ok.example.com/dup.pdf" }, "dup.pdf", "paused");
  const afterDup = (await kState.sendRuntimeMessage({ type: "gannet-browser-kept" })).items;
  equal(afterDup.filter((r) => r.id === 9).length, 1, "Deduplicates duplicate download id");
  for (let i = 100; i < 160; i++) {
    kBox.recordBrowserKeptDownload({ id: i }, "x".repeat(150) + ".pdf", "offline");
  }
  const capped = (await kState.sendRuntimeMessage({ type: "gannet-browser-kept" })).items;
  equal(capped.length, 50, "Caps browserKeptDownloads at 50 entries");
  equal(capped[0].id, 159, "Keeps newest entries at the front");
  equal(capped[0].name.length, 120, "Truncates stored name to 120 chars");
}

console.log(`background-capture: ${checks} checks passed`);
