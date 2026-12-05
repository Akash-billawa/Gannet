import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const bgSource = readFileSync(join(here, "background.js"), "utf8");
const takeoverSource = readFileSync(join(here, "takeover.js"), "utf8");
const specialKeysSource = readFileSync(join(here, "special-keys.js"), "utf8");

function makeBgSandbox({ connected = true, stored = {} } = {}) {
  const nativeMessages = [];
  const badgeUpdates = [];
  const cancelledDownloads = [];
  const messageListeners = [];
  const store = { ...stored };

  const sandbox = {
    URL, TextEncoder, console, Date, Math, parseInt, Number, String,
    Set, Map, Array, RegExp, Object, Promise, decodeURIComponent, encodeURIComponent,
    setTimeout, clearTimeout, setInterval, clearInterval,
    MutationObserver: class { observe() {} disconnect() {} },
    navigator: { userAgent: "Gannet-test" },
    nativeMessages,
    badgeUpdates,
    cancelledDownloads,
    store,
    chrome: {
      runtime: {
        lastError: null,
        getManifest: () => ({ version: "0.5.11" }),
        onMessage: { addListener: (fn) => messageListeners.push(fn) },
        onInstalled: { addListener: () => {} },
        onStartup: { addListener: () => {} },
        onConnect: { addListener: () => {} },
        sendMessage: () => {},
        sendNativeMessage: async (_host, msg) => {
          nativeMessages.push(msg);
          if (msg && msg.type === "gannet-status") {
            return { ok: true, connected };
          }
          if (msg && msg.type === "gannet-show") {
            return { ok: connected, connected, error: connected ? null : "offline" };
          }
          if (msg && msg.type === "gannet-config") {
            return { ok: true };
          }
          return { ok: connected, count: connected ? 1 : 0, error: connected ? null : "offline" };
        },
        getURL: (p) => `chrome-extension://test/${p || ""}`
      },
      permissions: {
        contains: async () => true,
        request: async () => true
      },
      storage: {
        local: {
          get: async (key) => (typeof key === "string" ? { [key]: store[key] } : { ...store }),
          set: async (data) => { Object.assign(store, data); }
        }
      },
      downloads: {
        search: async () => [],
        cancel: (id, cb) => { cancelledDownloads.push(id); cb?.(); },
        erase: async () => {},
        onCreated: { addListener: () => {} },
        onChanged: { addListener: () => {} }
      },
      contextMenus: {
        remove: (_id, cb) => cb?.(),
        removeAll: (cb) => cb?.(),
        create: (_p, cb) => cb?.(),
        update: (_id, _p, cb) => cb?.(),
        onClicked: { addListener: () => {} }
      },
      webRequest: {
        onBeforeRequest: { addListener: () => {} },
        onHeadersReceived: { addListener: () => {} },
        onCompleted: { addListener: () => {} },
        onErrorOccurred: { addListener: () => {} }
      },
      action: {
        setBadgeText: async (arg) => { badgeUpdates.push({ kind: "text", ...arg }); },
        setBadgeBackgroundColor: async (arg) => { badgeUpdates.push({ kind: "color", ...arg }); },
        onClicked: { addListener: () => {} }
      },
      tabs: {
        query: async () => [{ id: 7, url: "https://example.com/watch" }],
        sendMessage: async () => {},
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

  const dispatch = (msg, sender = {}) => new Promise((resolve) => {
    for (const fn of messageListeners) {
      const keepOpen = fn(msg, sender, resolve);
      if (keepOpen !== true) return;
    }
  });
  sandbox.dispatch = dispatch;
  return sandbox;
}

// 1. gannet-popup-state reports host connection, paused flag, and tab streams
{
  const s = makeBgSandbox({ connected: true });
  s.record({ tabId: 7 }, {
    url: "https://cdn.example.com/video.m3u8",
    stream: "hls",
    kind: "stream",
    size: 0,
    name: "video"
  });
  const state = await s.dispatch({ type: "gannet-popup-state", tabId: 7, url: "https://example.com/watch" });
  assert.equal(state.ok, true);
  assert.equal(state.connected, true);
  assert.equal(state.paused, false);
  assert.equal(state.version, "0.5.11");
  assert.equal(state.streams.length, 1);
  assert.equal(state.streams[0].url, "https://cdn.example.com/video.m3u8");
}

// 2. gannet-show-app forwards gannet-show native command
{
  const s = makeBgSandbox({ connected: true });
  const reply = await s.dispatch({ type: "gannet-show-app" });
  assert.equal(reply.ok, true);
  assert.equal(reply.connected, true);
  assert.ok(s.nativeMessages.some((m) => m.type === "gannet-show"));
}

// 3. gannet-set-paused persists paused state, updates badge to amber OFF, and skips onBrowserDownload
{
  const s = makeBgSandbox({ connected: true });
  const toggled = await s.dispatch({ type: "gannet-set-paused", paused: true });
  assert.equal(toggled.ok, true);
  assert.equal(toggled.paused, true);
  assert.equal(s.store.capturePaused, true);
  assert.ok(s.badgeUpdates.some((b) => b.kind === "text" && b.text === "OFF"));
  assert.ok(s.badgeUpdates.some((b) => b.kind === "color" && b.color === "#d97706"));

  const prevCount = s.nativeMessages.length;
  await s.onBrowserDownload({
    id: 501,
    url: "https://cdn.example.com/archive.zip",
    state: "in_progress",
    startTime: new Date().toISOString()
  });
  assert.equal(s.nativeMessages.length, prevCount, "paused capture must not forward browser download");
  assert.equal(s.cancelledDownloads.length, 0);
}

// 4. takeover.js respects paused state unless forced modifier key is held
{
  const sent = [];
  const clickListeners = [];
  const configMsgListeners = [];
  const anchor = {
    href: "https://cdn.example.com/setup.exe",
    hasAttribute: () => false,
    getAttribute: () => "",
    closest: (sel) => (sel === "a[href]" ? anchor : null)
  };
  const sandbox = {
    URL, URLSearchParams, console, Date, Node: { TEXT_NODE: 3 },
    location: { href: "https://example.com/", pathname: "/", hash: "", hostname: "example.com" },
    window: { addEventListener: () => {} },
    document: {
      addEventListener: (ev, fn) => { if (ev === "click") clickListeners.push(fn); }
    },
    chrome: {
      runtime: {
        lastError: null,
        onMessage: { addListener: (fn) => configMsgListeners.push(fn) },
        sendMessage: (msg, cb) => {
          if (msg.type === "gannet-config-request") {
            cb?.({ ok: true, paused: true, forceCaptureKey: "ctrl", preventCaptureKey: "alt" });
            return;
          }
          sent.push(msg);
          cb?.({ ok: true });
        }
      }
    }
  };
  sandbox.globalThis = sandbox;
  vm.createContext(sandbox);
  vm.runInContext(specialKeysSource, sandbox, { filename: "special-keys.js" });
  vm.runInContext(takeoverSource, sandbox, { filename: "takeover.js" });

  let preventedNormal = false;
  clickListeners[0]({
    isTrusted: true, defaultPrevented: false, button: 0, target: anchor,
    ctrlKey: false, metaKey: false, shiftKey: false, altKey: false,
    preventDefault: () => { preventedNormal = true; },
    stopPropagation: () => {},
    stopImmediatePropagation: () => {}
  });
  assert.equal(preventedNormal, false, "normal click passes through while paused");
  assert.equal(sent.length, 0);

  let preventedForced = false;
  clickListeners[0]({
    isTrusted: true, defaultPrevented: false, button: 0, target: anchor,
    ctrlKey: true, metaKey: false, shiftKey: false, altKey: false,
    preventDefault: () => { preventedForced = true; },
    stopPropagation: () => {},
    stopImmediatePropagation: () => {}
  });
  assert.equal(preventedForced, true, "Ctrl+click still forces capture while paused");
  assert.equal(sent.length, 1);
  assert.equal(sent[0].forced, true);
}

console.log("popup: all 4 scenarios passed");
