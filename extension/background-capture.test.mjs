import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const bgSource = readFileSync(join(here, "background.js"), "utf8");

function makeSandbox(options = {}) {
  const state = {
    searchHandler: options.searchHandler || (async () => []),
    nativeHandler: options.nativeHandler || (async () => ({ ok: true })),
    cancelCalls: [],
    downloadCalls: [],
    nativeCalls: [],
    orderLog: [],
    createdListener: null,
    determiningListener: null
  };

  const storage = {
    local: {
      get: async () => ({}),
      set: async () => ({})
    }
  };
  if (options.withSessionStorage) {
    storage.session = {
      get: async () => ({}),
      set: async () => ({})
    };
  }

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
    navigator: { userAgent: "Mozilla/5.0 Test" },
    setInterval: () => 0,
    clearInterval: () => 0,
    MutationObserver: class { constructor() {} observe() {} disconnect() {} },
    decodeURIComponent,
    encodeURIComponent,
    chrome: {
      runtime: {
        lastError: null,
        onMessage: { addListener: () => {} },
        onInstalled: { addListener: () => {} },
        onStartup: { addListener: () => {} },
        sendMessage: () => {},
        sendNativeMessage: async (host, message) => {
          state.nativeCalls.push({ host, message });
          state.orderLog.push(["native", message && message.type]);
          return state.nativeHandler(host, message);
        },
        getURL: () => "chrome-extension://test/"
      },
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
  return { sandbox, state };
}

const { sandbox, state } = makeSandbox();
const { settleOpaqueDownload, isCapturableUrl } = sandbox;

let checks = 0;
function equal(actual, expected, desc) {
  assert.equal(actual, expected, desc);
  checks++;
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

console.log(`background-capture: ${checks} checks passed`);
