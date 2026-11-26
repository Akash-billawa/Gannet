import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const webappMainSrc = readFileSync(join(here, "webapp_download_main.js"), "utf8");
const takeoverSrc = readFileSync(join(here, "takeover.js"), "utf8");
const bgSrc = readFileSync(join(here, "background.js"), "utf8");

function makePortPair() {
  const portListeners = [];
  const bgListeners = [];
  const bgDisconnect = [];
  const clientDisconnect = [];
  const clientPort = {
    name: "readm-stream-port",
    postMessage: (m) => queueMicrotask(() => bgListeners.forEach((fn) => fn(m))),
    onMessage: { addListener: (fn) => portListeners.push(fn) },
    onDisconnect: { addListener: (fn) => clientDisconnect.push(fn) }
  };
  const bgPort = {
    name: "readm-stream-port",
    postMessage: (m) => queueMicrotask(() => portListeners.forEach((fn) => fn(m))),
    onMessage: { addListener: (fn) => bgListeners.push(fn) },
    onDisconnect: { addListener: (fn) => bgDisconnect.push(fn) }
  };
  return { clientPort, bgPort };
}

async function createStreamHarness({ fetchMap = {}, pushStatus = 200, fsFiles = {} } = {}) {
  const nativeIframeSets = [];
  const nativeAnchorClicks = [];
  const revokedUrls = [];
  const pushedChunks = [];
  const openedNative = [];
  const finishedStreams = [];
  let connectHandler = null;

  // 1. Background sandbox
  const bgSandbox = {
    URL, TextEncoder, TextDecoder, console, Date, Math, parseInt, Number, String,
    Set, Map, Array, RegExp, Uint8Array, Promise,
    atob: (s) => Buffer.from(s, "base64").toString("binary"),
    btoa: (s) => Buffer.from(s, "binary").toString("base64"),
    setTimeout, clearTimeout, setInterval: () => 0, clearInterval: () => 0,
    decodeURIComponent, encodeURIComponent,
    navigator: { userAgent: "TestBrave/1.0" },
    MutationObserver: class { constructor() {} observe() {} disconnect() {} },
    fetch: async (url, init) => {
      if (url.includes("/push/")) {
        if (pushStatus !== 200) return { ok: false, status: pushStatus };
        pushedChunks.push(new Uint8Array(init.body));
        return { ok: true, status: 200 };
      }
      if (url.includes("/finish/")) {
        finishedStreams.push({ url, body: JSON.parse(init.body || "{}") });
        return { ok: true, status: 200 };
      }
      if (url.includes("/cancel/")) {
        return { ok: true, status: 200 };
      }
      return { ok: false, status: 404 };
    },
    chrome: {
      runtime: {
        onMessage: { addListener: () => {} },
        onConnect: { addListener: (fn) => { connectHandler = fn; } },
        onInstalled: { addListener: () => {} },
        onStartup: { addListener: () => {} },
        sendMessage: () => {},
        sendNativeMessage: async (_host, msg) => {
          openedNative.push(msg);
          if (msg && msg.type === "readm-stream-open") {
            return {
              ok: true,
              streamId: "s1",
              token: "tok1",
              pushUrl: "http://127.0.0.1:9999/push/s1",
              finishUrl: "http://127.0.0.1:9999/finish/s1",
              cancelUrl: "http://127.0.0.1:9999/cancel/s1"
            };
          }
          return { ok: true };
        },
        getURL: () => "chrome-extension://test/"
      },
      storage: { local: { get: async () => ({}), set: async () => ({}) } },
      downloads: {
        search: async () => [],
        cancel: () => {},
        erase: () => {},
        onCreated: { addListener: () => {} },
        onChanged: { addListener: () => {} }
      },
      contextMenus: { removeAll: (cb) => cb && cb(), create: () => {}, onClicked: { addListener: () => {} } },
      webRequest: {
        onBeforeRequest: { addListener: () => {} },
        onHeadersReceived: { addListener: () => {} },
        onCompleted: { addListener: () => {} },
        onErrorOccurred: { addListener: () => {} }
      },
      action: { setBadgeText: () => {}, setBadgeBackgroundColor: () => {}, onClicked: { addListener: () => {} } },
      tabs: { query: async () => [], onUpdated: { addListener: () => {} }, onRemoved: { addListener: () => {} } },
      cookies: { getAll: async () => [] }
    }
  };
  vm.createContext(bgSandbox);
  vm.runInContext(bgSrc, bgSandbox, { filename: "background.js" });

  // 2. Shared DOM/window event hub simulating MAIN + ISOLATED worlds on https://web.telegram.org/k/
  const windowListeners = [];
  const docListeners = [];

  class HTMLIFrameElement {}
  Object.defineProperty(HTMLIFrameElement.prototype, "src", {
    configurable: true,
    enumerable: true,
    get() { return this._src || ""; },
    set(v) { this._src = v; nativeIframeSets.push(v); }
  });
  class HTMLAnchorElement {
    constructor() { this.attrs = {}; }
    getAttribute(k) { return this.attrs[k] ?? null; }
    hasAttribute(k) { return k in this.attrs || (k === "download" && typeof this.download === "string"); }
    closest(sel) { return sel === "a[href]" ? this : null; }
  }
  HTMLAnchorElement.prototype.click = function () { nativeAnchorClicks.push(this.href); };
  HTMLAnchorElement.prototype.dispatchEvent = function () { return true; };

  class Element {}
  Element.prototype.setAttribute = function (k, v) {
    if (this instanceof HTMLIFrameElement && k === "src") {
      this._src = v;
      nativeIframeSets.push(v);
    }
    if (this.attrs) this.attrs[k] = String(v);
  };
  Object.setPrototypeOf(HTMLIFrameElement.prototype, Element.prototype);
  Object.setPrototypeOf(HTMLAnchorElement.prototype, Element.prototype);

  const pageWindow = {
    location: { href: "https://web.telegram.org/k/", hostname: "web.telegram.org", pathname: "/k/", hash: "" },
    showSaveFilePicker: () => {},
    open: () => null,
    webkitResolveLocalFileSystemURL: (url, okCb, errCb) => {
      const f = fsFiles[url];
      if (!f) { errCb?.(new Error("not found")); return; }
      okCb({
        file: (fileOk) => fileOk({
          name: f.name,
          size: f.bytes.byteLength,
          type: f.mime || "application/octet-stream",
          stream: () => ({
            getReader: () => {
              let done = false;
              return {
                read: async () => {
                  if (done) return { done: true };
                  done = true;
                  return { done: false, value: f.bytes };
                },
                cancel: async () => {}
              };
            }
          })
        })
      });
    },
    addEventListener: (_t, fn) => windowListeners.push(fn),
    removeEventListener: (t, fn) => {
      const idx = windowListeners.indexOf(fn);
      if (idx >= 0) windowListeners.splice(idx, 1);
    },
    postMessage: (data) => {
      const evt = { source: pageWindow, data };
      queueMicrotask(() => {
        for (const fn of [...windowListeners]) fn(evt);
      });
    },
    fetch: async (url) => {
      const entry = fetchMap[url];
      if (!entry) return { ok: false, status: 404 };
      let idx = 0;
      const chunks = entry.chunks || [];
      let cancelled = false;
      return {
        ok: true,
        status: 200,
        headers: {
          get: (name) => entry.headers[name.toLowerCase()] ?? entry.headers[name] ?? null
        },
        body: {
          cancel: async () => { cancelled = true; entry.onCancel?.(); },
          getReader: () => ({
            read: async () => {
              if (cancelled || idx >= chunks.length) return { done: true };
              return { done: false, value: chunks[idx++] };
            },
            cancel: async () => { cancelled = true; entry.onCancel?.(); }
          })
        }
      };
    }
  };
  pageWindow.Window = function () {};
  pageWindow.Window.prototype = { showSaveFilePicker: () => {} };

  const sharedUrl = Object.assign(function (...args) {
    return new URL(...args);
  }, {
    revokeObjectURL: (u) => revokedUrls.push(u)
  });

  const sharedDoc = {
    baseURI: "https://web.telegram.org/k/",
    addEventListener: (_t, fn) => docListeners.push(fn),
    querySelector: () => null
  };

  // Inject MAIN world webapp_download_main.js
  const mainSandbox = {
    window: pageWindow,
    document: sharedDoc,
    location: pageWindow.location,
    URL: sharedUrl,
    HTMLIFrameElement,
    HTMLAnchorElement,
    Element,
    Node: { TEXT_NODE: 3 },
    Map, Set, Array, Object, Promise, Uint8Array, Number, String, Date, Math, RegExp,
    setTimeout, clearTimeout, console, decodeURIComponent, encodeURIComponent
  };
  vm.createContext(mainSandbox);
  vm.runInContext(webappMainSrc, mainSandbox, { filename: "webapp_download_main.js" });

  // Inject ISOLATED world takeover.js
  const isolatedSandbox = {
    window: pageWindow,
    document: sharedDoc,
    location: pageWindow.location,
    URL: sharedUrl,
    Node: { TEXT_NODE: 3 },
    Map, Set, Array, Object, Promise, Uint8Array, Number, String, Date, Math, RegExp,
    btoa: (s) => Buffer.from(s, "binary").toString("base64"),
    chrome: {
      runtime: {
        sendMessage: (_m, cb) => cb && cb({ ok: true }),
        connect: ({ name }) => {
          const { clientPort, bgPort } = makePortPair();
          assert.equal(name, "readm-stream-port");
          connectHandler(bgPort);
          return clientPort;
        }
      }
    },
    console
  };
  isolatedSandbox.globalThis = isolatedSandbox;
  vm.createContext(isolatedSandbox);
  vm.runInContext(takeoverSrc, isolatedSandbox, { filename: "takeover.js" });

  return {
    pageWindow,
    sharedUrl,
    HTMLIFrameElement,
    HTMLAnchorElement,
    nativeIframeSets,
    nativeAnchorClicks,
    revokedUrls,
    pushedChunks,
    openedNative,
    finishedStreams
  };
}

// Scenario 1: Telegram Web K ServiceWorker hidden iframe ("d/72322117")
{
  const payloadBytes = new Uint8Array([0x50, 0x4b, 0x03, 0x04, 0x01, 0x02]);
  const H = await createStreamHarness({
    fetchMap: {
      "https://web.telegram.org/k/d/72322117": {
        headers: {
          "content-disposition": "attachment; filename=\"fallback.apk\"; filename*=UTF-8''CapCraft%20v0.0.15-beta%20%40freesoft_android.apk",
          "content-length": String(payloadBytes.length),
          "content-type": "application/vnd.android.package-archive"
        },
        chunks: [payloadBytes.slice(0, 3), payloadBytes.slice(3)]
      }
    }
  });

  assert.equal(H.pageWindow.showSaveFilePicker, undefined, "showSaveFilePicker is disabled");

  const iframe = new H.HTMLIFrameElement();
  iframe.src = "d/72322117";

  await new Promise((r) => setTimeout(r, 80));

  assert.equal(H.nativeIframeSets.length, 0, "Telegram SW iframe is intercepted before native src triggers Brave download");
  assert.equal(H.openedNative.length, 1, "opens ReaDM stream via native host");
  assert.equal(H.openedNative[0].type, "readm-stream-open");
  assert.equal(H.openedNative[0].url, "https://web.telegram.org/k/d/72322117");
  assert.equal(H.openedNative[0].name, "CapCraft v0.0.15-beta @freesoft_android.apk");
  assert.equal(H.openedNative[0].fileSize, payloadBytes.length);
  assert.equal(H.openedNative[0].source, "telegram");

  const combined = Buffer.concat(H.pushedChunks.map((c) => Buffer.from(c)));
  assert.deepEqual(new Uint8Array(combined), payloadBytes, "reassembled pushed bytes match APK stream byte-for-byte");
  assert.equal(H.finishedStreams.length, 1, "signals finish when stream ends");
}

// Scenario 2: Telegram Web A detached <a download href=".../download/..."> via link.click()
{
  const data = new Uint8Array([10, 20, 30, 40]);
  const H = await createStreamHarness({
    fetchMap: {
      "https://web.telegram.org/a/download/doc99?token=xyz": {
        headers: {
          "content-length": "4",
          "content-type": "video/mp4"
        },
        chunks: [data]
      }
    }
  });

  const a = new H.HTMLAnchorElement();
  a.href = "https://web.telegram.org/a/download/doc99?token=xyz";
  a.download = "Clip.mp4";
  a.attrs.href = a.href;
  a.attrs.download = a.download;
  a.click();

  await new Promise((r) => setTimeout(r, 80));
  assert.equal(H.nativeAnchorClicks.length, 0, "detached Web A download link intercepted before native click");
  assert.equal(H.openedNative[0].name, "Clip.mp4");
  assert.deepEqual(H.pushedChunks[0], data);
  assert.equal(H.finishedStreams.length, 1);
}

// Scenario 3: Blob anchor + delayed URL.revokeObjectURL
{
  const blobBytes = new Uint8Array([77, 88, 99]);
  const blobUrl = "blob:https://web.telegram.org/1234-5678";
  const H = await createStreamHarness({
    fetchMap: {
      [blobUrl]: {
        headers: { "content-length": "3", "content-type": "application/zip" },
        chunks: [blobBytes]
      }
    }
  });

  const a = new H.HTMLAnchorElement();
  a.href = blobUrl;
  a.download = "Archive.zip";
  a.attrs.href = blobUrl;
  a.attrs.download = "Archive.zip";
  a.dispatchEvent({ type: "click" });
  H.sharedUrl.revokeObjectURL(blobUrl);

  assert.equal(H.revokedUrls.length, 0, "revokeObjectURL deferred while stream reads blob");

  await new Promise((r) => setTimeout(r, 80));
  assert.equal(H.revokedUrls.length, 1, "deferred revokeObjectURL releases after stream finishes");
  assert.deepEqual(H.pushedChunks[0], blobBytes);
}

// Scenario 4: Non-download iframe passes untouched
{
  const H = await createStreamHarness();
  const iframe = new H.HTMLIFrameElement();
  iframe.src = "https://www.youtube.com/embed/dQw4w9WgXcQ";
  assert.deepEqual(H.nativeIframeSets, ["https://www.youtube.com/embed/dQw4w9WgXcQ"], "non-download iframe passes straight through");
  assert.equal(H.openedNative.length, 0);
}

// Scenario 5: Cancellation (HTTP 410 from BrowserStreamServer) aborts reader
{
  let cancelledInSw = false;
  const H = await createStreamHarness({
    pushStatus: 410,
    fetchMap: {
      "https://web.telegram.org/k/d/888": {
        headers: { "content-disposition": "attachment; filename=\"test.apk\"", "content-length": "100" },
        chunks: [new Uint8Array([1, 2, 3]), new Uint8Array([4, 5, 6])],
        onCancel: () => { cancelledInSw = true; }
      }
    }
  });

  const iframe = new H.HTMLIFrameElement();
  iframe.src = "d/888";
  await new Promise((r) => setTimeout(r, 80));
  assert.equal(cancelledInSw, true, "browser reader cancels SW stream when ReaDM returns 410");
}

// Scenario 6: "showSaveFilePicker" is truly absent ("in window" === false) & filesystem: URLs stream safely
{
  const fsBytes = new Uint8Array([37, 80, 68, 70, 45]);
  const fsUrl = "filesystem:https://mega.nz/temporary/doc.pdf";
  const H = await createStreamHarness({
    fsFiles: {
      [fsUrl]: { name: "MegaBook.pdf", mime: "application/pdf", bytes: fsBytes }
    }
  });

  assert.equal("showSaveFilePicker" in H.pageWindow, false, "in-operator returns false so FS API detection falls back safely");
  const a = new H.HTMLAnchorElement();
  a.href = fsUrl;
  a.download = "MegaBook.pdf";
  a.attrs.href = fsUrl;
  a.attrs.download = "MegaBook.pdf";
  a.click();

  await new Promise((r) => setTimeout(r, 80));
  assert.equal(H.nativeAnchorClicks.length, 0, "filesystem: URL anchor click intercepted without fetch()");
  assert.equal(H.openedNative.length, 1);
  assert.equal(H.openedNative[0].url, fsUrl);
  assert.equal(H.openedNative[0].name, "MegaBook.pdf");
  assert.deepEqual(H.pushedChunks[0], fsBytes);
}

// Scenario 7: MEGA folder Download dropdown & single-file click takeover in takeover.js
{
  const megaTakeovers = [];
  const docListeners = [];
  let selectedEls = [];
  const makeBtn = (label, { cls = "", inMenu = false, card = null } = {}) => ({
    innerText: label,
    className: cls,
    classList: { contains: (c) => cls.split(" ").includes(c) },
    getAttribute: () => "",
    matches: (sel) => sel.split(",").some((s) => cls.includes(s.trim().replace(".", ""))),
    closest: (sel) => {
      if (sel.includes("mega-node")) return card;
      if (sel.includes("button")) return null;
      return inMenu && sel.includes("fm-download-items") ? {} : null;
    }
  });

  const stdBtn = makeBtn("Standard download", { cls: "mega-component button", inMenu: true });
  stdBtn.closest = (sel) => (sel.includes("button") ? stdBtn : (sel.includes("fm-download-items") ? {} : null));
  const zipBtn = makeBtn("Download as a ZIP file", { cls: "mega-component button", inMenu: true });
  zipBtn.closest = (sel) => (sel.includes("button") ? zipBtn : null);
  const topDownloadBtn = makeBtn("Download", { cls: "mega-component fm-download button" });
  topDownloadBtn.closest = (sel) => (sel.includes("button") ? topDownloadBtn : null);

  const megaSandbox = {
    window: { addEventListener: () => {} },
    location: {
      href: "https://mega.nz/folder/GbgVmQDA#zFhTzK6S8JJOkz86EMMaxA",
      origin: "https://mega.nz",
      hostname: "mega.nz",
      pathname: "/folder/GbgVmQDA",
      hash: "#zFhTzK6S8JJOkz86EMMaxA"
    },
    document: {
      addEventListener: (_t, fn) => docListeners.push(fn),
      querySelectorAll: () => selectedEls,
      querySelector: () => null
    },
    URL,
    URLSearchParams,
    Node: { TEXT_NODE: 3 },
    chrome: {
      runtime: {
        lastError: null,
        sendMessage: (msg, cb) => {
          if (msg && msg.type === "readm-takeover") megaTakeovers.push(msg);
          cb?.({ ok: msg?.type === "readm-takeover" ? true : false });
        }
      }
    },
    console
  };
  megaSandbox.globalThis = megaSandbox;
  vm.createContext(megaSandbox);
  vm.runInContext(takeoverSrc, megaSandbox, { filename: "takeover.js" });

  const clickHandler = docListeners.find(Boolean);
  // 1. Clicking top "Download" with 0 items selected passes through so Mega opens its menu
  let preventedTop = false;
  clickHandler({
    isTrusted: true, defaultPrevented: false, button: 0, target: topDownloadBtn,
    preventDefault: () => { preventedTop = true; }, stopPropagation: () => {}, stopImmediatePropagation: () => {}
  });
  assert.equal(preventedTop, false, "top Download opens Mega menu when 0 items are selected");

  // 2. Clicking "Standard download" intercepts immediately with folder URL
  let preventedStd = false;
  clickHandler({
    isTrusted: true, defaultPrevented: false, button: 0, target: stdBtn,
    preventDefault: () => { preventedStd = true; }, stopPropagation: () => {}, stopImmediatePropagation: () => {}
  });
  assert.equal(preventedStd, true);
  assert.equal(megaTakeovers[0].url, "https://mega.nz/folder/GbgVmQDA#zFhTzK6S8JJOkz86EMMaxA");

  // 3. Clicking "Download as a ZIP file" adds mega_mode=zip before #key
  clickHandler({
    isTrusted: true, defaultPrevented: false, button: 0, target: zipBtn,
    preventDefault: () => {}, stopPropagation: () => {}, stopImmediatePropagation: () => {}
  });
  assert.equal(megaTakeovers[1].url, "https://mega.nz/folder/GbgVmQDA?mega_mode=zip#zFhTzK6S8JJOkz86EMMaxA");

  // 4. Selecting 1 file card + clicking Download sends canonical /file/{nodeId} URL
  selectedEls = [{ id: "vaIBRKgS", classList: { contains: () => false } }];
  clickHandler({
    isTrusted: true, defaultPrevented: false, button: 0, target: topDownloadBtn,
    preventDefault: () => {}, stopPropagation: () => {}, stopImmediatePropagation: () => {}
  });
  assert.equal(megaTakeovers[2].url, "https://mega.nz/folder/GbgVmQDA#zFhTzK6S8JJOkz86EMMaxA/file/vaIBRKgS");

  // 5. Selecting multiple cards + clicking "Download as a ZIP file" preserves mega_mode=zip and all IDs
  selectedEls = [
    { id: "vaIBRKgS", classList: { contains: () => false } },
    { id: "yOIxkKAJ", classList: { contains: () => false } },
    { id: "aGBnHCyL", classList: { contains: () => false } }
  ];
  clickHandler({
    isTrusted: true, defaultPrevented: false, button: 0, target: zipBtn,
    preventDefault: () => {}, stopPropagation: () => {}, stopImmediatePropagation: () => {}
  });
  assert.equal(
    megaTakeovers[3].url,
    "https://mega.nz/folder/GbgVmQDA?mega_mode=zip&mega_sel=vaIBRKgS%2CyOIxkKAJ%2CaGBnHCyL#zFhTzK6S8JJOkz86EMMaxA");

  // 6. Clicking selection-bar icon button (data-simpletip="Download") captures selected items
  const statusBarBtn = {
    innerText: "",
    textContent: "",
    className: "mega-component js-statusbarbtn download",
    classList: { contains: (c) => c === "download" },
    getAttribute: (name) => (name === "data-simpletip" ? "Download" : ""),
    matches: (sel) => sel.split(",").some((s) => s.trim() === ".js-statusbarbtn.download"),
    closest: (sel) => (sel.includes("button") ? statusBarBtn : null)
  };
  clickHandler({
    isTrusted: true, defaultPrevented: false, button: 0, target: statusBarBtn,
    preventDefault: () => {}, stopPropagation: () => {}, stopImmediatePropagation: () => {}
  });
  assert.equal(
    megaTakeovers[4].url,
    "https://mega.nz/folder/GbgVmQDA?mega_sel=vaIBRKgS%2CyOIxkKAJ%2CaGBnHCyL#zFhTzK6S8JJOkz86EMMaxA");
}

console.log("stream-bridge: all 7 scenarios passed");
