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
    name: "gannet-stream-port",
    postMessage: (m) => queueMicrotask(() => bgListeners.forEach((fn) => fn(m))),
    onMessage: { addListener: (fn) => portListeners.push(fn) },
    onDisconnect: { addListener: (fn) => clientDisconnect.push(fn) }
  };
  const bgPort = {
    name: "gannet-stream-port",
    postMessage: (m) => queueMicrotask(() => portListeners.forEach((fn) => fn(m))),
    onMessage: { addListener: (fn) => bgListeners.push(fn) },
    onDisconnect: { addListener: (fn) => bgDisconnect.push(fn) }
  };
  return { clientPort, bgPort };
}

async function createStreamHarness({ fetchMap = {}, fetchFn = null, pushStatus = 200, openOk = true, fsFiles = {}, pageLocation = null } = {}) {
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
      const tokenHdr = init && init.headers && (init.headers["X-Gannet-Stream-Token"] || init.headers["x-gannet-stream-token"]);
      if (url.includes("/push/")) {
        assert.equal(tokenHdr, "tok1", "push sends X-Gannet-Stream-Token header");
        if (pushStatus !== 200) return { ok: false, status: pushStatus };
        pushedChunks.push(new Uint8Array(init.body));
        return { ok: true, status: 200 };
      }
      if (url.includes("/finish/")) {
        assert.equal(tokenHdr, "tok1", "finish sends X-Gannet-Stream-Token header");
        finishedStreams.push({ url, body: JSON.parse(init.body || "{}") });
        return { ok: true, status: 200 };
      }
      if (url.includes("/cancel/")) {
        assert.equal(tokenHdr, "tok1", "cancel sends X-Gannet-Stream-Token header");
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
          if (msg && msg.type === "gannet-stream-open") {
            if (!openOk) return { ok: false, error: "stream bridge unavailable" };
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

  class HTMLIFrameElement {
    constructor() { this.attrs = {}; }
  }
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
    location: pageLocation || { href: "https://web.telegram.org/k/", hostname: "web.telegram.org", pathname: "/k/", hash: "" },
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
    fetch: async (url, init) => {
      if (typeof fetchFn === "function") return fetchFn(url, init);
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
    baseURI: (pageLocation && pageLocation.href) || "https://web.telegram.org/k/",
    addEventListener: (_t, fn) => docListeners.push(fn),
    querySelector: () => null
  };

  const originalSetAttribute = Element.prototype.setAttribute;
  const originalIframeSrcSet = Object.getOwnPropertyDescriptor(HTMLIFrameElement.prototype, "src").set;
  const originalWindowOpen = pageWindow.open;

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
          assert.equal(name, "gannet-stream-port");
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
    Element,
    HTMLIFrameElement,
    HTMLAnchorElement,
    originalSetAttribute,
    originalIframeSrcSet,
    originalWindowOpen,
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
  assert.equal(H.openedNative.length, 1, "opens Gannet stream via native host");
  assert.equal(H.openedNative[0].type, "gannet-stream-open");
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
  assert.equal(cancelledInSw, true, "browser reader cancels SW stream when Gannet returns 410");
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
          if (msg && msg.type === "gannet-takeover") megaTakeovers.push(msg);
          cb?.({ ok: msg?.type === "gannet-takeover" ? true : false });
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

// Scenario 8: Non-Telegram hosts (e.g. claude.ai) leave Element.prototype.setAttribute, iframe.src, and window.open untouched
{
  const artifactBytes = new Uint8Array([1, 2, 3, 4]);
  const blobUrl = "blob:https://claude.ai/abcd-1234";
  const H = await createStreamHarness({
    pageLocation: {
      href: "https://claude.ai/chat/ea8e5e49-0635-4dcd-95f8-369674b6280c",
      hostname: "claude.ai",
      pathname: "/chat/ea8e5e49-0635-4dcd-95f8-369674b6280c",
      hash: ""
    },
    fetchMap: {
      [blobUrl]: {
        headers: { "content-length": "4", "content-type": "text/plain" },
        chunks: [artifactBytes]
      }
    }
  });

  assert.equal(H.Element.prototype.setAttribute, H.originalSetAttribute, "Element.prototype.setAttribute stays native on non-Telegram hosts");
  assert.equal(Object.prototype.hasOwnProperty.call(H.HTMLIFrameElement.prototype, "setAttribute"), false, "HTMLIFrameElement.prototype.setAttribute is not overridden on non-Telegram hosts");
  assert.equal(Object.getOwnPropertyDescriptor(H.HTMLIFrameElement.prototype, "src").set, H.originalIframeSrcSet, "HTMLIFrameElement.prototype.src stays native on non-Telegram hosts");
  assert.equal(H.pageWindow.open, H.originalWindowOpen, "window.open stays native on non-Telegram hosts");

  const iframe = new H.HTMLIFrameElement();
  iframe.setAttribute("allow", "fullscreen");
  iframe.setAttribute("allowfullscreen", "");
  assert.equal(iframe.attrs.allowfullscreen, "", "iframe attribute calls bypass extension stack frames");

  const a = new H.HTMLAnchorElement();
  a.href = blobUrl;
  a.download = "artifact.txt";
  a.attrs.href = blobUrl;
  a.attrs.download = "artifact.txt";
  a.click();

  await new Promise((r) => setTimeout(r, 80));
  assert.equal(H.openedNative.length, 1, "blob download still captured on non-Telegram host");
  assert.equal(H.openedNative[0].name, "artifact.txt");
  assert.deepEqual(H.pushedChunks[0], artifactBytes);
}

// Scenario 9: Telegram host keeps Element.prototype.setAttribute untouched while hooking HTMLIFrameElement.prototype.setAttribute
{
  const payload = new Uint8Array([9, 8, 7]);
  const H = await createStreamHarness({
    fetchMap: {
      "https://web.telegram.org/k/d/999": {
        headers: { "content-disposition": "attachment; filename=\"tg.bin\"", "content-length": "3" },
        chunks: [payload]
      }
    }
  });

  assert.equal(H.Element.prototype.setAttribute, H.originalSetAttribute, "Element.prototype.setAttribute stays native even on Telegram");
  const iframe = new H.HTMLIFrameElement();
  iframe.setAttribute("src", "d/999");

  await new Promise((r) => setTimeout(r, 80));
  assert.equal(H.nativeIframeSets.length, 0, "HTMLIFrameElement.prototype.setAttribute intercepts Telegram SW iframe src");
  assert.equal(H.openedNative.length, 1);
  assert.equal(H.openedNative[0].name, "tg.bin");
}

// Scenario 10: Popup trigger (__gannetStreamTrigger) on Telegram Web K /k/stream/{json} with multi-chunk 206 Partial Content
{
  const part1 = new Uint8Array([10, 20, 30]);
  const part2 = new Uint8Array([40, 50, 60]);
  const full = new Uint8Array([10, 20, 30, 40, 50, 60]);
  const streamUrl = "https://web.telegram.org/k/stream/%7B%22dcId%22%3A2%2C%22size%22%3A6%2C%22mimeType%22%3A%22video%2Fmp4%22%2C%22fileName%22%3A%22Telegram%20Clip.mp4%22%7D";
  const rangeCalls = [];

  const H = await createStreamHarness({
    fetchFn: async (url, init) => {
      assert.equal(url, streamUrl);
      const rangeHdr = init && init.headers && (init.headers.Range || init.headers.range);
      rangeCalls.push(rangeHdr || "");
      if (rangeHdr === "bytes=0-") {
        let sent = false;
        return {
          ok: true,
          status: 206,
          headers: {
            get: (name) => {
              const k = name.toLowerCase();
              if (k === "content-type") return "video/mp4";
              if (k === "content-length") return "3";
              if (k === "content-range") return "bytes 0-2/6";
              return null;
            }
          },
          body: {
            cancel: async () => {},
            getReader: () => ({
              read: async () => {
                if (sent) return { done: true };
                sent = true;
                return { done: false, value: part1 };
              },
              cancel: async () => {}
            })
          }
        };
      }
      if (rangeHdr === "bytes=3-") {
        let sent = false;
        return {
          ok: true,
          status: 206,
          headers: {
            get: (name) => {
              const k = name.toLowerCase();
              if (k === "content-type") return "video/mp4";
              if (k === "content-length") return "3";
              if (k === "content-range") return "bytes 3-5/6";
              return null;
            }
          },
          body: {
            cancel: async () => {},
            getReader: () => ({
              read: async () => {
                if (sent) return { done: true };
                sent = true;
                return { done: false, value: part2 };
              },
              cancel: async () => {}
            })
          }
        };
      }
      return { ok: false, status: 404 };
    }
  });

  const triggerResults = [];
  H.pageWindow.addEventListener("message", (evt) => {
    if (evt.data && evt.data.__gannetStreamCtrl === "trigger-result") {
      triggerResults.push(evt.data);
    }
  });

  H.pageWindow.postMessage({
    __gannetStreamTrigger: {
      triggerId: "trg-10",
      url: streamUrl,
      name: ""
    }
  }, "*");

  await new Promise((r) => setTimeout(r, 120));
  assert.deepEqual(rangeCalls, ["bytes=0-", "bytes=3-"], "fetches sequential 206 byte ranges from SW");
  assert.equal(H.openedNative.length, 1);
  assert.equal(H.openedNative[0].type, "gannet-stream-open");
  assert.equal(H.openedNative[0].name, "Telegram Clip.mp4");
  assert.equal(H.openedNative[0].fileSize, 6);
  assert.equal(H.openedNative[0].source, "telegram");
  const combined = Buffer.concat(H.pushedChunks.map((c) => Buffer.from(c)));
  assert.deepEqual(new Uint8Array(combined), full, "reassembles all 206 range chunks byte-for-byte");
  assert.equal(H.finishedStreams.length, 1, "finishes stream after final range");
  assert.equal(triggerResults.length, 1);
  assert.equal(triggerResults[0].ok, true);
  assert.equal(triggerResults[0].name, "Telegram Clip.mp4");
}

// Scenario 11: Extension popup (gannet-media with tabId) routes Telegram Web A /a/progressive/ to active tab instead of BatchCaptureRequest
{
  const tabMessages = [];
  const nativeCalls = [];
  const bgListeners = [];
  const bgSandbox = {
    URL, TextEncoder, TextDecoder, console, Date, Math, parseInt, Number, String,
    Set, Map, Array, RegExp, Uint8Array, Promise,
    setTimeout, clearTimeout, setInterval: () => 0, clearInterval: () => 0,
    decodeURIComponent, encodeURIComponent,
    navigator: { userAgent: "Test/1.0" },
    MutationObserver: class { constructor() {} observe() {} disconnect() {} },
    chrome: {
      runtime: {
        lastError: null,
        onMessage: { addListener: (fn) => bgListeners.push(fn) },
        onConnect: { addListener: () => {} },
        onInstalled: { addListener: () => {} },
        onStartup: { addListener: () => {} },
        sendMessage: () => {},
        sendNativeMessage: async (_h, m) => { nativeCalls.push(m); return { ok: true }; },
        getURL: () => "chrome-extension://test/"
      },
      permissions: { contains: async () => true, request: async () => true },
      storage: { local: { get: async () => ({}), set: async () => ({}) } },
      downloads: { search: async () => [], cancel: () => {}, erase: () => {}, onCreated: { addListener: () => {} }, onChanged: { addListener: () => {} } },
      contextMenus: { removeAll: (cb) => cb && cb(), create: () => {}, onClicked: { addListener: () => {} } },
      webRequest: { onBeforeRequest: { addListener: () => {} }, onHeadersReceived: { addListener: () => {} }, onCompleted: { addListener: () => {} }, onErrorOccurred: { addListener: () => {} } },
      action: { setBadgeText: () => {}, setBadgeBackgroundColor: () => {}, onClicked: { addListener: () => {} } },
      tabs: {
        query: async () => [],
        sendMessage: (tabId, msg, opts, cb) => {
          tabMessages.push({ tabId, msg, opts });
          cb?.({ ok: true, count: 1, name: "Video.mp4" });
        },
        onUpdated: { addListener: () => {} },
        onRemoved: { addListener: () => {} }
      },
      cookies: { getAll: async () => [] }
    }
  };
  vm.createContext(bgSandbox);
  vm.runInContext(bgSrc, bgSandbox, { filename: "background.js" });

  const reply = await new Promise((resolve) => {
    for (const fn of bgListeners) {
      if (fn({
        type: "gannet-media",
        tabId: 42,
        items: [{ url: "https://web.telegram.org/a/progressive/doc42", name: "Video.mp4", kind: "video", stream: "" }]
      }, {}, resolve) === true) return;
    }
  });
  assert.equal(reply.ok, true);
  assert.equal(nativeCalls.length, 0, "does NOT send Telegram SW URL directly to native BatchCaptureRequest");
  assert.equal(tabMessages.length, 1, "routes Telegram SW URL to tab stream bridge");
  assert.equal(tabMessages[0].tabId, 42);
  assert.equal(tabMessages[0].msg.type, "gannet-trigger-browser-stream");
  assert.equal(tabMessages[0].msg.items[0].url, "https://web.telegram.org/a/progressive/doc42");
}

// Scenario 12: media.js collect() + sendItems() on Telegram Web K <video src="/k/stream/{json}">
{
  const payload = new Uint8Array([1, 2, 3, 4, 5]);
  const streamUrl = "https://web.telegram.org/k/stream/%7B%22dcId%22%3A2%2C%22size%22%3A5%2C%22mimeType%22%3A%22video%2Fmp4%22%2C%22fileName%22%3A%22Lecture%2001.mp4%22%7D";
  const H = await createStreamHarness({
    fetchMap: {
      [streamUrl]: {
        headers: { "content-type": "video/mp4", "content-length": "5" },
        chunks: [payload]
      }
    }
  });

  const mediaSrc = readFileSync(join(here, "media.js"), "utf8");
  const runtimeMessages = [];
  const makeEl = (tag) => ({
    tagName: (tag || "div").toUpperCase(),
    style: {},
    dataset: {},
    classList: { add: () => {}, remove: () => {}, toggle: () => {} },
    replaceChildren: () => {},
    append: () => {},
    appendChild: () => {},
    removeChild: () => {},
    setAttribute: () => {},
    getAttribute: () => "",
    hasAttribute: () => false,
    addEventListener: () => {},
    removeEventListener: () => {},
    querySelector: () => null,
    querySelectorAll: () => [],
    closest: () => null,
    attachShadow: () => makeEl("shadow")
  });
  const videoEl = Object.assign(makeEl("video"), {
    src: streamUrl,
    currentSrc: streamUrl,
    videoHeight: 1920,
    duration: 12,
    paused: false,
    getBoundingClientRect: () => ({ width: 640, height: 360, top: 0, left: 0 }),
    getAttribute: (k) => (k === "src" ? streamUrl : "")
  });

  const mediaDoc = {
    title: "Telegram Web",
    baseURI: "https://web.telegram.org/k/",
    documentElement: makeEl("html"),
    body: makeEl("body"),
    createElement: makeEl,
    addEventListener: () => {},
    querySelector: (sel) => (sel === "video" ? videoEl : null),
    querySelectorAll: (sel) => (sel.includes("video") ? [videoEl] : [])
  };
  const mediaSandbox = {
    window: H.pageWindow,
    document: mediaDoc,
    location: H.pageWindow.location,
    URL,
    Node: { TEXT_NODE: 3 },
    console,
    Set, Map, Array, Object, RegExp, String, Number, Math, parseInt, Date, Promise,
    setInterval: () => 0,
    clearInterval: () => 0,
    setTimeout,
    clearTimeout,
    requestAnimationFrame: () => 0,
    MutationObserver: class { constructor() {} observe() {} disconnect() {} },
    decodeURIComponent,
    encodeURIComponent,
    ReadmMediaPolicy: {
      filterCandidates: (list) => list,
      panelSuppressed: () => false,
      normalizeMinSizeMb: () => 1,
      normalizeAllowTs: () => true
    },
    chrome: {
      runtime: {
        id: "test-ext",
        lastError: null,
        sendMessage: (msg, cb) => {
          runtimeMessages.push(msg);
          cb?.({ ok: true });
        }
      }
    }
  };
  mediaSandbox.globalThis = mediaSandbox;
  vm.createContext(mediaSandbox);
  vm.runInContext(mediaSrc, mediaSandbox, { filename: "media.js" });

  const candidates = mediaSandbox.window.__gannetMedia.items();
  assert.equal(candidates.length, 1, "detects Telegram Web K /k/stream/ video");
  assert.equal(candidates[0].format, "MP4", "format is clean MP4 without %22%7D");
  assert.equal(candidates[0].downloadFileName, "Lecture 01 - quality 1920p HD.mp4", "clean filename without .mp4%22%7d");
  assert.equal(candidates[0].size, 5, "extracts byte size from stream JSON");

  mediaSandbox.window.__gannetMedia.sendItems([candidates[0]]);
  await new Promise((r) => setTimeout(r, 100));

  assert.equal(runtimeMessages.filter((m) => m.type === "gannet-media").length, 0, "does NOT send Telegram SW stream to gannet-media");
  assert.equal(H.openedNative.length, 1, "opens browser stream bridge instead");
  assert.equal(H.openedNative[0].type, "gannet-stream-open");
  assert.equal(H.openedNative[0].name, "Lecture 01 - quality 1920p HD.mp4");
  assert.deepEqual(new Uint8Array(Buffer.concat(H.pushedChunks.map((c) => Buffer.from(c)))), payload);
}

// Scenario 13: Telegram /k/d/ iframe falls back to browser download when Gannet host open fails
{
  const payload = new Uint8Array([1, 2, 3, 4]);
  const H = await createStreamHarness({
    openOk: false,
    fetchMap: {
      "https://web.telegram.org/k/d/555": {
        headers: {
          "content-disposition": "attachment; filename=\"doc.docx\"",
          "content-length": "4"
        },
        chunks: [payload]
      }
    }
  });

  const iframe = new H.HTMLIFrameElement();
  iframe.src = "d/555";
  await new Promise((r) => setTimeout(r, 80));

  assert.equal(H.openedNative.length, 1);
  assert.deepEqual(H.nativeIframeSets, ["d/555"], "falls back to native iframe src when Gannet stream open fails");
}

// Scenario 14: Full connectNative stream bridge (btoa in MAIN world + gannet-stream-open/chunk/finish without browser fetch to 127.0.0.1)
{
  const payload = new Uint8Array(186438);
  for (let i = 0; i < payload.length; i++) payload[i] = i & 0xff;
  const blobUrl = "blob:https://chatgpt.com/report-updated-docx";
  const nativeFrames = [];
  const bgFetchCalls = [];
  const pushedPayloads = [];
  const nativePortListeners = [];
  let connectHandler = null;

  const bgSandbox = {
    URL, TextEncoder, TextDecoder, console, Date, Math, parseInt, Number, String,
    Set, Map, Array, RegExp, Uint8Array, Promise,
    atob: (s) => Buffer.from(s, "base64").toString("binary"),
    btoa: (s) => Buffer.from(s, "binary").toString("base64"),
    setTimeout, clearTimeout, setInterval: () => 0, clearInterval: () => 0,
    decodeURIComponent, encodeURIComponent,
    navigator: { userAgent: "TestBrave/1.0" },
    MutationObserver: class { constructor() {} observe() {} disconnect() {} },
    fetch: async (url) => {
      bgFetchCalls.push(url);
      throw new Error("Service worker loopback fetch must not be called when connectNative is available");
    },
    chrome: {
      runtime: {
        lastError: null,
        onMessage: { addListener: () => {} },
        onConnect: { addListener: (fn) => { connectHandler = fn; } },
        onInstalled: { addListener: () => {} },
        onStartup: { addListener: () => {} },
        sendMessage: () => {},
        connectNative: (hostName) => {
          assert.equal(hostName, "com.gannet.host");
          return {
            onMessage: { addListener: (fn) => nativePortListeners.push(fn) },
            onDisconnect: { addListener: () => {} },
            postMessage: (msg) => {
              nativeFrames.push(msg);
              queueMicrotask(() => {
                let reply = { ok: false, reqId: msg.reqId };
                if (msg.type === "gannet-stream-open") {
                  reply = {
                    ok: true,
                    reqId: msg.reqId,
                    streamId: "s14",
                    token: "tok14",
                    pushUrl: "http://127.0.0.1:45222/push/s14",
                    finishUrl: "http://127.0.0.1:45222/finish/s14",
                    cancelUrl: "http://127.0.0.1:45222/cancel/s14"
                  };
                } else if (msg.type === "gannet-stream-chunk") {
                  assert.equal(msg.token, "tok14");
                  assert.equal(msg.pushUrl, "http://127.0.0.1:45222/push/s14");
                  pushedPayloads.push(Buffer.from(msg.b64, "base64"));
                  reply = { ok: true, reqId: msg.reqId };
                } else if (msg.type === "gannet-stream-finish" || msg.type === "gannet-stream-cancel") {
                  assert.equal(msg.token, "tok14");
                  reply = { ok: true, reqId: msg.reqId };
                }
                for (const fn of nativePortListeners) fn(reply);
              });
            }
          };
        },
        getURL: () => "chrome-extension://test/"
      },
      storage: { local: { get: async () => ({}), set: async () => ({}) } },
      downloads: { search: async () => [], cancel: () => {}, erase: () => {}, onCreated: { addListener: () => {} }, onChanged: { addListener: () => {} } },
      contextMenus: { removeAll: (cb) => cb && cb(), create: () => {}, onClicked: { addListener: () => {} } },
      webRequest: { onBeforeRequest: { addListener: () => {} }, onHeadersReceived: { addListener: () => {} }, onCompleted: { addListener: () => {} }, onErrorOccurred: { addListener: () => {} } },
      action: { setBadgeText: () => {}, setBadgeBackgroundColor: () => {}, onClicked: { addListener: () => {} } },
      tabs: { query: async () => [], onUpdated: { addListener: () => {} }, onRemoved: { addListener: () => {} } },
      cookies: { getAll: async () => [] }
    }
  };
  vm.createContext(bgSandbox);
  vm.runInContext(bgSrc, bgSandbox, { filename: "background.js" });

  const windowListeners = [];
  class HTMLIFrameElement { constructor() { this.attrs = {}; } }
  Object.defineProperty(HTMLIFrameElement.prototype, "src", { configurable: true, enumerable: true, get() { return this._src || ""; }, set(v) { this._src = v; } });
  class HTMLAnchorElement {
    constructor() { this.attrs = {}; }
    getAttribute(k) { return this.attrs[k] ?? null; }
    hasAttribute(k) { return k in this.attrs || (k === "download" && typeof this.download === "string"); }
    closest(sel) { return sel === "a[href]" ? this : null; }
  }
  HTMLAnchorElement.prototype.click = function () {};
  HTMLAnchorElement.prototype.dispatchEvent = function () { return true; };
  class Element {}
  Element.prototype.setAttribute = function () {};
  Object.setPrototypeOf(HTMLIFrameElement.prototype, Element.prototype);
  Object.setPrototypeOf(HTMLAnchorElement.prototype, Element.prototype);

  const pageWindow = {
    location: { href: "https://chatgpt.com/c/123", hostname: "chatgpt.com", pathname: "/c/123", hash: "" },
    addEventListener: (_t, fn) => windowListeners.push(fn),
    removeEventListener: (_t, fn) => { const idx = windowListeners.indexOf(fn); if (idx >= 0) windowListeners.splice(idx, 1); },
    postMessage: (data) => {
      const evt = { source: pageWindow, data };
      queueMicrotask(() => { for (const fn of [...windowListeners]) fn(evt); });
    },
    fetch: async (url) => {
      assert.equal(url, blobUrl);
      let sent = false;
      return {
        ok: true,
        status: 200,
        headers: {
          get: (k) => k.toLowerCase() === "content-length" ? String(payload.length)
            : (k.toLowerCase() === "content-type" ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document" : null)
        },
        body: {
          cancel: async () => {},
          getReader: () => ({
            read: async () => {
              if (sent) return { done: true };
              sent = true;
              return { done: false, value: payload };
            },
            cancel: async () => {}
          })
        }
      };
    }
  };
  const sharedUrl = Object.assign((...a) => new URL(...a), { revokeObjectURL: () => {} });
  const sharedDoc = { baseURI: "https://chatgpt.com/c/123", addEventListener: () => {}, querySelector: () => null };

  const mainSandbox = {
    window: pageWindow, document: sharedDoc, location: pageWindow.location, URL: sharedUrl,
    HTMLIFrameElement, HTMLAnchorElement, Element, Node: { TEXT_NODE: 3 },
    Map, Set, Array, Object, Promise, Uint8Array, Number, String, Date, Math, RegExp,
    btoa: (s) => Buffer.from(s, "binary").toString("base64"),
    setTimeout, clearTimeout, console, decodeURIComponent, encodeURIComponent
  };
  vm.createContext(mainSandbox);
  vm.runInContext(webappMainSrc, mainSandbox, { filename: "webapp_download_main.js" });

  const isolatedSandbox = {
    window: pageWindow, document: sharedDoc, location: pageWindow.location, URL: sharedUrl,
    Node: { TEXT_NODE: 3 }, Map, Set, Array, Object, Promise, Uint8Array, Number, String, Date, Math, RegExp,
    btoa: (s) => Buffer.from(s, "binary").toString("base64"),
    chrome: {
      runtime: {
        sendMessage: (_m, cb) => cb && cb({ ok: true }),
        connect: ({ name }) => {
          const { clientPort, bgPort } = makePortPair();
          assert.equal(name, "gannet-stream-port");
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

  const a = new HTMLAnchorElement();
  a.href = blobUrl;
  a.download = "Report_Updated.docx";
  a.attrs.href = blobUrl;
  a.attrs.download = "Report_Updated.docx";
  a.click();

  await new Promise((r) => setTimeout(r, 150));
  assert.equal(bgFetchCalls.length, 0, "never uses browser fetch() to 127.0.0.1 when connectNative is present");
  assert.equal(nativeFrames.filter((m) => m.type === "gannet-stream-open").length, 1);
  assert.equal(nativeFrames.filter((m) => m.type === "gannet-stream-chunk").length, 2, "splits 186438 bytes into two 128KB chunks");
  assert.equal(nativeFrames.filter((m) => m.type === "gannet-stream-finish").length, 1);
  assert.deepEqual(new Uint8Array(Buffer.concat(pushedPayloads)), payload, "186438-byte DOCX arrives intact via native bridge");
}

console.log("stream-bridge: all 14 scenarios passed");
