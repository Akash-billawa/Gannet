import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const bgSource = readFileSync(join(here, "background.js"), "utf8");
const takeoverSource = readFileSync(join(here, "takeover.js"), "utf8");
const specialKeysSource = readFileSync(join(here, "special-keys.js"), "utf8");
const popupHtml = readFileSync(join(here, "popup.html"), "utf8");
const popupCss = readFileSync(join(here, "popup.css"), "utf8");
const popupJs = readFileSync(join(here, "popup.js"), "utf8");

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
        getManifest: () => ({ version: "1.2.0" }),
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

class FakeElement {
  constructor(tagName = "div", id = "") {
    this.tagName = String(tagName).toUpperCase();
    this.id = id;
    this.hidden = false;
    this.disabled = false;
    this.textContent = "";
    this.title = "";
    this._classSet = new Set();
    this._attrs = new Map();
    this._listeners = new Map();
    this.children = [];
    this.focused = false;
    this.classList = {
      add: (...names) => {
        for (const name of names) {
          if (name) this._classSet.add(name);
        }
      },
      remove: (...names) => {
        for (const name of names) this._classSet.delete(name);
      },
      toggle: (name, force) => {
        if (force === true) {
          this._classSet.add(name);
          return true;
        }
        if (force === false) {
          this._classSet.delete(name);
          return false;
        }
        if (this._classSet.has(name)) {
          this._classSet.delete(name);
          return false;
        }
        this._classSet.add(name);
        return true;
      },
      contains: (name) => this._classSet.has(name)
    };
  }

  get className() {
    return Array.from(this._classSet).join(" ");
  }

  set className(val) {
    this._classSet.clear();
    const parts = String(val || "").split(/\s+/).filter(Boolean);
    for (const part of parts) this._classSet.add(part);
  }

  setAttribute(name, value) {
    this._attrs.set(String(name), String(value));
  }

  getAttribute(name) {
    return this._attrs.has(String(name)) ? this._attrs.get(String(name)) : null;
  }

  removeAttribute(name) {
    this._attrs.delete(String(name));
  }

  addEventListener(type, fn) {
    const key = String(type);
    if (!this._listeners.has(key)) this._listeners.set(key, []);
    this._listeners.get(key).push(fn);
  }

  dispatchEvent(type, event = {}) {
    const ev = {
      type,
      target: this,
      preventDefaultCalled: false,
      preventDefault() { this.preventDefaultCalled = true; },
      ...event
    };
    const list = this._listeners.get(String(type)) || [];
    for (const fn of list) fn(ev);
    return ev;
  }

  click() {
    if (this.disabled) return;
    this.dispatchEvent("click");
  }

  focus() {
    this.focused = true;
    if (this._ownerDocument) {
      this._ownerDocument.activeElement = this;
    }
  }

  appendChild(child) {
    if (child) this.children.push(child);
    return child;
  }

  replaceChildren(...nodes) {
    this.children = nodes.filter(Boolean);
  }
}

async function flushMicrotasks(rounds = 24) {
  for (let i = 0; i < rounds; i++) {
    await Promise.resolve();
  }
}

function makePopupSandbox({
  tab = { id: 7, url: "https://example.com/watch" },
  state = {},
  keptItems = [],
  onMessage = null,
  includeConnect = true
} = {}) {
  const elements = new Map();
  const createdElements = [];
  const sentMessages = [];
  const ports = [];
  const iconUpdates = [];
  let connectCount = 0;

  const doc = {
    activeElement: null,
    getElementById: (id) => {
      const key = String(id);
      if (!elements.has(key)) {
        const el = new FakeElement("div", key);
        el._ownerDocument = doc;
        elements.set(key, el);
      }
      return elements.get(key);
    },
    createElement: (tag) => {
      const el = new FakeElement(tag);
      el._ownerDocument = doc;
      createdElements.push(el);
      return el;
    }
  };

  // Seed initial hidden states matching popup.html defaults.
  doc.getElementById("version-badge").textContent = "v1.2.0";
  doc.getElementById("status-speed").hidden = true;
  doc.getElementById("update-notice").hidden = true;
  doc.getElementById("settings-panel").hidden = true;
  doc.getElementById("settings-btn").setAttribute("aria-expanded", "false");
  doc.getElementById("cookies-btn").hidden = true;
  doc.getElementById("feedback-bar").hidden = true;
  doc.getElementById("site-hint").hidden = true;
  doc.getElementById("kept-list").hidden = true;

  const defaultState = {
    ok: true,
    connected: true,
    paused: false,
    version: "1.2.0",
    streams: [],
    mediaPanelMinSizeMb: 1,
    mediaPanelAllowTs: true,
    excludedSites: [],
    sessionBrowserSites: [],
    hasCookiesPermission: true,
    ...state
  };

  const makePort = (opts) => {
    const msgListeners = [];
    const discListeners = [];
    const port = {
      name: opts && opts.name,
      posted: [],
      disconnectCount: 0,
      onMessage: { addListener: (fn) => msgListeners.push(fn) },
      onDisconnect: { addListener: (fn) => discListeners.push(fn) },
      postMessage: (m) => { port.posted.push(m); },
      disconnect: () => { port.disconnectCount++; },
      push: (m) => {
        for (const fn of msgListeners) fn(m);
      },
      triggerDisconnect: () => {
        for (const fn of discListeners) fn();
      }
    };
    return port;
  };

  const runtime = {
    lastError: null,
    sendMessage: (msg, cb) => {
      sentMessages.push(msg);
      const finish = (reply) => {
        Promise.resolve().then(() => cb?.(reply));
      };
      if (onMessage) {
        const custom = onMessage(msg, defaultState);
        if (custom !== undefined) {
          if (custom && typeof custom.then === "function") {
            custom.then((resolved) => cb?.(resolved));
            return;
          }
          finish(custom);
          return;
        }
      }
      if (msg && msg.type === "gannet-popup-state") {
        finish({ ...defaultState });
        return;
      }
      if (msg && msg.type === "gannet-browser-kept") {
        finish({ ok: true, items: keptItems.slice() });
        return;
      }
      finish({ ok: true });
    }
  };

  if (includeConnect) {
    runtime.connect = (opts) => {
      connectCount++;
      const port = makePort(opts);
      ports.push(port);
      return port;
    };
  }

  const sandbox = {
    URL,
    console,
    Date,
    Math,
    Number,
    String,
    Array,
    Object,
    Promise,
    Set,
    Map,
    RegExp,
    document: doc,
    window: { matchMedia: () => ({ matches: false }), addEventListener: () => {} },
    chrome: {
      runtime,
      tabs: {
        query: async () => (tab ? [tab] : [])
      },
      action: {
        setIcon: (arg) => { iconUpdates.push(arg); }
      }
    }
  };

  vm.createContext(sandbox);
  vm.runInContext(popupJs, sandbox, { filename: "popup.js" });

  return {
    sandbox,
    document: doc,
    getEl: (id) => doc.getElementById(id),
    createdElements,
    sentMessages,
    ports,
    iconUpdates,
    get connectCount() { return connectCount; },
    flush: flushMicrotasks
  };
}

// --- Background sandbox scenarios (1-4) ---

// 1. gannet-popup-state reports host connection, paused flag, version 1.2.0, site arrays, and tab streams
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
  assert.equal(state.version, "1.2.0");
  assert.ok(Array.isArray(state.excludedSites), "excludedSites must be an array");
  assert.ok(Array.isArray(state.sessionBrowserSites), "sessionBrowserSites must be an array");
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

// --- Fake-DOM popup.js tests (a-g) ---

// a) Init: version, no gannet-show-app, paused switch, cookies visibility, no native messaging
{
  const p1 = makePopupSandbox({
    state: { version: "1.2.0", paused: true, hasCookiesPermission: false, connected: false }
  });
  await p1.flush();
  assert.equal(p1.getEl("version-badge").textContent, "v1.2.0");
  assert.equal(p1.getEl("pause-toggle").getAttribute("aria-checked"), "false");
  assert.equal(p1.getEl("cookies-btn").hidden, false);
  assert.equal(p1.getEl("open-app-btn").textContent, "Start Gannet");
  assert.equal(p1.sentMessages.some((m) => m.type === "gannet-show-app"), false);
  assert.equal(p1.connectCount, 1);
  assert.equal(p1.ports[0].name, "gannet-popup");
  assert.equal(p1.ports[0].posted.length, 0);

  p1.ports[0].push({
    type: "gannet-status-update",
    status: { ok: true, connected: true, totalSpeedBytesPerSec: 1536, activeCount: 1, capabilities: { liveSpeed: true }, legacyApp: false }
  });
  await p1.flush();
  assert.equal(p1.sentMessages.some((m) => m.type === "gannet-show-app"), false);
  assert.equal(p1.ports[0].posted.length, 0);

  const p2 = makePopupSandbox({
    state: { version: "1.2.0", paused: false, hasCookiesPermission: true, connected: true }
  });
  await p2.flush();
  assert.equal(p2.getEl("pause-toggle").getAttribute("aria-checked"), "true");
  assert.equal(p2.getEl("cookies-btn").hidden, true);
  assert.equal(p2.getEl("open-app-btn").textContent, "Open App");
  assert.equal(p2.sentMessages.some((m) => m.type === "gannet-show-app"), false);
  assert.equal("sendNativeMessage" in p2.sandbox.chrome.runtime, false);
}

// b) Status via port: live speed, 0 B/s, legacy update notice, disconnected, partial status, transitions, disconnect
{
  const p = makePopupSandbox({ state: { connected: false } });
  await p.flush();
  const port = p.ports[0];

  // Offline -> connected refreshes both state and browser-kept
  const beforeOnlineCount = p.sentMessages.length;
  port.push({
    type: "gannet-status-update",
    status: { ok: true, connected: true, totalSpeedBytesPerSec: 1536, activeCount: 2, capabilities: { liveSpeed: true }, legacyApp: false }
  });
  await p.flush();
  assert.equal(p.getEl("status-speed").hidden, false);
  assert.equal(p.getEl("status-speed").textContent, "1.5 KB/s");
  assert.equal(p.getEl("open-app-btn").textContent, "Open App");
  assert.equal(p.getEl("status-text").textContent, "Gannet is running");
  assert.equal(p.getEl("update-notice").hidden, true);
  const afterOnline = p.sentMessages.slice(beforeOnlineCount).map((m) => m.type);
  assert.ok(afterOnline.includes("gannet-popup-state"), "offline->online must refresh popup state");
  assert.ok(afterOnline.includes("gannet-browser-kept"), "offline->online must refresh browser-kept list");

  // 0 B/s formatting
  port.push({
    type: "gannet-status-update",
    status: { ok: true, connected: true, totalSpeedBytesPerSec: 0, activeCount: 0, capabilities: { liveSpeed: true }, legacyApp: false }
  });
  assert.equal(p.getEl("status-speed").hidden, false);
  assert.equal(p.getEl("status-speed").textContent, "0 B/s");

  // Bytes and MB formatting
  port.push({
    type: "gannet-status-update",
    status: { ok: true, connected: true, totalSpeedBytesPerSec: 512, capabilities: { liveSpeed: true }, legacyApp: false }
  });
  assert.equal(p.getEl("status-speed").textContent, "512 B/s");

  port.push({
    type: "gannet-status-update",
    status: { ok: true, connected: true, totalSpeedBytesPerSec: 1048576, capabilities: { liveSpeed: true }, legacyApp: false }
  });
  assert.equal(p.getEl("status-speed").textContent, "1.0 MB/s");

  // Legacy app
  port.push({
    type: "gannet-status-update",
    status: { ok: true, connected: true, totalSpeedBytesPerSec: null, activeCount: null, capabilities: null, legacyApp: true }
  });
  assert.equal(p.getEl("update-notice").hidden, false);
  assert.match(p.getEl("update-notice").textContent, /Update Gannet/);
  assert.equal(p.getEl("status-speed").hidden, true);
  assert.equal(p.getEl("status-speed").textContent, "");
  assert.match(p.getEl("site-hint").textContent, /Update Gannet/);

  // Disconnected
  const beforeOfflineCount = p.sentMessages.length;
  port.push({
    type: "gannet-status-update",
    status: { ok: true, connected: false, totalSpeedBytesPerSec: null, activeCount: null, capabilities: null, legacyApp: false }
  });
  await p.flush();
  assert.equal(p.getEl("open-app-btn").textContent, "Start Gannet");
  assert.ok(p.getEl("status-dot").classList.contains("status-offline"));
  assert.equal(p.getEl("status-speed").hidden, true);
  assert.equal(p.getEl("update-notice").hidden, true);
  assert.match(p.getEl("site-hint").textContent, /Start Gannet/);
  const afterOffline = p.sentMessages.slice(beforeOfflineCount).map((m) => m.type);
  assert.ok(afterOffline.includes("gannet-popup-state"), "online->offline must refresh popup state");

  // Partial / null status objects must not throw
  port.push({ type: "gannet-status-update", status: {} });
  port.push({ type: "gannet-status-update", status: null });
  port.push({ type: "gannet-status-update" });
  assert.equal(p.getEl("open-app-btn").textContent, "Start Gannet");

  // Disconnect keeps last rendered state and does not reconnect
  port.push({
    type: "gannet-status-update",
    status: { ok: true, connected: true, totalSpeedBytesPerSec: 2048, capabilities: { liveSpeed: true }, legacyApp: false }
  });
  port.triggerDisconnect();
  await p.flush();
  assert.equal(p.connectCount, 1);
  assert.equal(p.getEl("open-app-btn").textContent, "Open App");
  assert.equal(p.getEl("status-speed").textContent, "2.0 KB/s");
}

// c) Start Gannet button: disables while sending, handles ok and failure replies
{
  let resolveShow = null;
  const p = makePopupSandbox({
    state: { connected: false },
    onMessage: (msg) => {
      if (msg.type === "gannet-show-app") {
        return new Promise((resolve) => { resolveShow = resolve; });
      }
      return undefined;
    }
  });
  await p.flush();

  const btn = p.getEl("open-app-btn");
  assert.equal(btn.textContent, "Start Gannet");
  btn.click();
  assert.equal(btn.disabled, true);
  assert.equal(p.sentMessages.filter((m) => m.type === "gannet-show-app").length, 1);

  resolveShow({ ok: true, connected: true });
  await p.flush();
  assert.equal(btn.disabled, false);
  assert.equal(btn.textContent, "Open App");
  assert.equal(p.getEl("status-text").textContent, "Gannet is running");
  assert.equal(p.getEl("feedback-bar").textContent, "Gannet is ready.");
  assert.equal(p.getEl("feedback-bar").hidden, false);

  btn.click();
  assert.equal(btn.disabled, true);
  resolveShow({ ok: false, connected: false, error: "Could not start desktop app." });
  await p.flush();
  assert.equal(btn.disabled, false);
  assert.equal(btn.textContent, "Start Gannet");
  assert.ok(p.getEl("status-dot").classList.contains("status-offline"));
  assert.ok(p.getEl("feedback-bar").classList.contains("is-error"));
  assert.equal(p.getEl("feedback-bar").textContent, "Could not start desktop app.");
}

// d) Kept list: tags, XSS-safe textContent, reason mapping, order, empty state, 50-row cap
{
  const xssName = "<img src=x onerror=alert(1)>";
  const items = [
    { id: 5, name: xssName, reason: "site-rule" },
    { id: 4, name: "paused-file.zip", reason: "paused" },
    { id: 3, name: "alt-file.bin", reason: "force-browser" },
    { id: 2, name: "offline-file.pdf", reason: "offline" },
    { id: 1, name: "other-file.iso", reason: "mystery" }
  ];
  const p = makePopupSandbox({ keptItems: items });
  await p.flush();

  assert.equal(p.getEl("kept-empty").hidden, true);
  assert.equal(p.getEl("kept-list").hidden, false);
  const rows = p.getEl("kept-list").children;
  assert.equal(rows.length, 5);
  assert.equal(p.createdElements.some((el) => el.tagName === "IMG"), false, "untrusted name must not create img element");

  const expectedReasons = ["Site rule", "Capture paused", "Alt / passed to browser", "Gannet was offline", "Browser"];
  for (let i = 0; i < rows.length; i++) {
    const tag = rows[i].children[0];
    const main = rows[i].children[1];
    assert.equal(tag.textContent, "Browser");
    assert.equal(main.children[0].textContent, items[i].name);
    assert.equal(main.children[0].title, items[i].name);
    assert.equal(main.children[1].textContent, expectedReasons[i]);
  }

  // Empty state
  const emptyPopup = makePopupSandbox({ keptItems: [] });
  await emptyPopup.flush();
  assert.equal(emptyPopup.getEl("kept-empty").hidden, false);
  assert.equal(emptyPopup.getEl("kept-list").hidden, true);
  assert.equal(emptyPopup.getEl("kept-list").children.length, 0);

  // >50 items renders exactly 50 rows
  const many = Array.from({ length: 65 }, (_, i) => ({
    id: 100 - i,
    name: `file-${i}.zip`,
    reason: "site-rule"
  }));
  const capPopup = makePopupSandbox({ keptItems: many });
  await capPopup.flush();
  assert.equal(capPopup.getEl("kept-list").children.length, 50);
  assert.equal(capPopup.getEl("kept-list").children[0].children[1].children[0].textContent, "file-0.zip");
  assert.equal(capPopup.getEl("kept-list").children[49].children[1].children[0].textContent, "file-49.zip");
}

// e) Site control: host normalization, initial modes, site-rule requests, errors, keyboard, non-http tab
{
  // Default use-gannet + trailing dot normalization
  const pDefault = makePopupSandbox({
    tab: { id: 7, url: "https://EXAMPLE.COM./watch?id=1" },
    state: { excludedSites: [], sessionBrowserSites: [] }
  });
  await pDefault.flush();
  assert.equal(pDefault.getEl("site-host").textContent, "example.com");
  assert.equal(pDefault.getEl("site-mode-use").getAttribute("aria-checked"), "true");
  assert.equal(pDefault.getEl("site-mode-use").getAttribute("tabindex"), "0");
  assert.equal(pDefault.getEl("site-mode-restart").getAttribute("aria-checked"), "false");
  assert.equal(pDefault.getEl("site-mode-always").getAttribute("aria-checked"), "false");

  // ArrowRight from selected radio activates next decision (browser-until-restart)
  pDefault.getEl("site-mode-use").dispatchEvent("keydown", { key: "ArrowRight" });
  await pDefault.flush();
  const arrowReq = pDefault.sentMessages.find((m) => m.type === "gannet-site-rule");
  assert.deepEqual({ ...arrowReq }, { type: "gannet-site-rule", site: "example.com", decision: "browser-until-restart" });

  // excludedSites -> always-browser checked, clicking Use Gannet sends use-gannet and updates on ok reply
  let resolveRule = null;
  const pExcluded = makePopupSandbox({
    state: { excludedSites: ["example.com"], sessionBrowserSites: [] },
    onMessage: (msg) => {
      if (msg.type === "gannet-site-rule") {
        return new Promise((resolve) => { resolveRule = resolve; });
      }
      return undefined;
    }
  });
  await pExcluded.flush();
  assert.equal(pExcluded.getEl("site-mode-always").getAttribute("aria-checked"), "true");

  pExcluded.getEl("site-mode-use").click();
  assert.equal(pExcluded.getEl("site-mode-use").disabled, true);
  assert.equal(pExcluded.getEl("site-mode-restart").disabled, true);
  assert.equal(pExcluded.getEl("site-mode-always").disabled, true);
  assert.deepEqual(
    { ...pExcluded.sentMessages.find((m) => m.type === "gannet-site-rule") },
    { type: "gannet-site-rule", site: "example.com", decision: "use-gannet" }
  );

  resolveRule({ ok: true, connected: true, mode: "use-gannet", blocked: false, sessionOverride: false });
  await pExcluded.flush();
  assert.equal(pExcluded.getEl("site-mode-use").getAttribute("aria-checked"), "true");
  assert.equal(pExcluded.getEl("site-mode-always").getAttribute("aria-checked"), "false");
  assert.equal(pExcluded.getEl("site-mode-use").disabled, false);
  assert.equal(pExcluded.getEl("feedback-bar").textContent, "Gannet will handle downloads on this site.");

  // sessionBrowserSites overrides excludedSites -> browser-until-restart checked
  const pSession = makePopupSandbox({
    state: { excludedSites: ["example.com"], sessionBrowserSites: ["example.com"] }
  });
  await pSession.flush();
  assert.equal(pSession.getEl("site-mode-restart").getAttribute("aria-checked"), "true");

  // Offline failure reverts selection, re-enables radios, mentions Start Gannet
  const pOfflineErr = makePopupSandbox({
    state: { connected: false, excludedSites: [], sessionBrowserSites: [] },
    onMessage: (msg) => {
      if (msg.type === "gannet-site-rule") {
        return { ok: false, connected: false, mode: msg.decision, error: "Gannet desktop app is not running" };
      }
      return undefined;
    }
  });
  await pOfflineErr.flush();
  pOfflineErr.getEl("site-mode-always").click();
  await pOfflineErr.flush();
  assert.equal(pOfflineErr.getEl("site-mode-use").getAttribute("aria-checked"), "true");
  assert.equal(pOfflineErr.getEl("site-mode-always").getAttribute("aria-checked"), "false");
  assert.equal(pOfflineErr.getEl("site-mode-always").disabled, false);
  assert.match(pOfflineErr.getEl("feedback-bar").textContent, /Start Gannet/);

  // Unsupported failure reverts, mentions Update Gannet, reveals update notice
  const pUnsupported = makePopupSandbox({
    state: { connected: true, excludedSites: [], sessionBrowserSites: [] },
    onMessage: (msg) => {
      if (msg.type === "gannet-site-rule") {
        return { ok: false, connected: true, mode: msg.decision, unsupported: true, error: "ERR_UNSUPPORTED_MESSAGE_TYPE" };
      }
      return undefined;
    }
  });
  await pUnsupported.flush();
  pUnsupported.getEl("site-mode-always").click();
  await pUnsupported.flush();
  assert.equal(pUnsupported.getEl("site-mode-use").getAttribute("aria-checked"), "true");
  assert.match(pUnsupported.getEl("feedback-bar").textContent, /Update Gannet/);
  assert.equal(pUnsupported.getEl("update-notice").hidden, false);

  // chrome://extensions disables radios, shows pages hint, sends no gannet-site-rule
  const pChrome = makePopupSandbox({
    tab: { id: 9, url: "chrome://extensions" }
  });
  await pChrome.flush();
  assert.equal(pChrome.getEl("site-host").textContent, "This page");
  assert.equal(pChrome.getEl("site-mode-use").disabled, true);
  assert.equal(pChrome.getEl("site-mode-restart").disabled, true);
  assert.equal(pChrome.getEl("site-mode-always").disabled, true);
  assert.equal(pChrome.getEl("site-hint").textContent, "Site controls work on http and https pages.");
  pChrome.getEl("site-mode-always").click();
  await pChrome.flush();
  assert.equal(pChrome.sentMessages.some((m) => m.type === "gannet-site-rule"), false);
}

// f) Settings panel: toggle, Esc closes + returns focus, pause, refresh, cookies
{
  const p = makePopupSandbox({
    state: { paused: false, hasCookiesPermission: false },
    onMessage: (msg) => {
      if (msg.type === "gannet-set-paused") return { ok: true, paused: msg.paused };
      if (msg.type === "gannet-refresh-config") return { ok: true };
      if (msg.type === "gannet-request-auth-permission") return { ok: true, granted: true };
      return undefined;
    }
  });
  await p.flush();

  const gear = p.getEl("settings-btn");
  const panel = p.getEl("settings-panel");
  assert.equal(panel.hidden, true);
  assert.equal(gear.getAttribute("aria-expanded"), "false");

  gear.click();
  assert.equal(panel.hidden, false);
  assert.equal(gear.getAttribute("aria-expanded"), "true");

  panel.dispatchEvent("keydown", { key: "Escape" });
  assert.equal(panel.hidden, true);
  assert.equal(gear.getAttribute("aria-expanded"), "false");
  assert.equal(gear.focused, true);

  // Reopen and exercise controls
  gear.click();
  p.getEl("pause-toggle").click();
  await p.flush();
  assert.deepEqual(
    { ...p.sentMessages.find((m) => m.type === "gannet-set-paused") },
    { type: "gannet-set-paused", paused: true }
  );
  assert.equal(p.getEl("pause-toggle").getAttribute("aria-checked"), "false");
  assert.equal(p.getEl("feedback-bar").textContent, "Auto-capture paused for this browser.");

  p.getEl("refresh-rules-btn").click();
  await p.flush();
  assert.ok(p.sentMessages.some((m) => m.type === "gannet-refresh-config"));
  assert.equal(p.getEl("feedback-bar").textContent, "Synced rules & keys from Gannet settings.");

  assert.equal(p.getEl("cookies-btn").hidden, false);
  p.getEl("cookies-btn").click();
  await p.flush();
  assert.ok(p.sentMessages.some((m) => m.type === "gannet-request-auth-permission"));
  assert.equal(p.getEl("cookies-btn").hidden, true);
  assert.equal(p.getEl("feedback-bar").textContent, "Site cookie access enabled for authenticated downloads.");
}

// g) Static checks on popup.html, popup.css, popup.js
{
  const requiredIds = [
    "version-badge",
    "status-dot",
    "status-text",
    "status-speed",
    "update-notice",
    "open-app-btn",
    "settings-btn",
    "settings-panel",
    "site-host",
    "site-mode-use",
    "site-mode-restart",
    "site-mode-always",
    "site-hint",
    "content",
    "kept-empty",
    "kept-list",
    "pause-toggle",
    "capture-subtext",
    "cookies-btn",
    "refresh-rules-btn",
    "feedback-bar"
  ];
  for (const id of requiredIds) {
    assert.ok(popupHtml.includes(`id="${id}"`), `popup.html missing id="${id}"`);
  }
  assert.match(popupHtml, /id="version-badge"[^>]*>v1\.2\.0</, "popup.html default version must be v1.2.0");
  assert.equal(/<(?:script|img|link)[^>]+(?:src|href)\s*=\s*["']https?:\/\//i.test(popupHtml), false, "no external http(s) assets in popup.html");

  assert.match(popupCss, /\.content\s*\{[^}]*overflow-y:\s*auto/s, "popup.css must set overflow-y: auto on .content");
  const heightMatch = popupCss.match(/\.shell\s*\{[^}]*height:\s*(\d+)px/s);
  assert.ok(heightMatch && Number(heightMatch[1]) <= 600, "popup.css .shell must define a fixed height <= 600px");
  assert.match(popupCss, /:root\s*\{[^}]*color-scheme:\s*dark/s, "popup.css must include dark :root tokens");
  assert.match(popupCss, /@media\s*\(\s*prefers-color-scheme:\s*light\s*\)\s*\{\s*:root\s*\{[^}]*color-scheme:\s*light/s, "popup.css must include light prefers-color-scheme tokens");

  assert.equal(/innerHTML|outerHTML|insertAdjacentHTML|querySelector|querySelectorAll/.test(popupJs), false, "popup.js must not use forbidden DOM APIs");
  assert.equal(/sendNativeMessage/.test(popupJs), false, "popup.js must not call sendNativeMessage");
  assert.equal(/Launch App/.test(popupJs), false, "popup.js must never say Launch App");
}

console.log("popup: all background + popup DOM + static scenarios passed");
