import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

// Regression tests for the FF-0013 incident: an eligible download link was
// handed to the connector, the native host ack did not come back, and the
// user saw the browser's own download complete with "decision: fallback-pass"
// and no capture in Gannet. These tests pin the exact behavior of the
// click-to-native-messaging handoff at document_start:
//   * host acks ok        -> no fallback marker, no navigation, no marker set
//   * host ack is not ok  -> fallback() is called exactly once,
//                           gannet-fallback is emitted exactly once (which sets
//                           the browser-pass marker), the page navigates
//   * host throws         -> same fallback path
//   * reply marked ignored-> navigates without a fallback marker
// Loads the ACTUAL takeover.js so the tested code is what ships.
const here = dirname(fileURLToPath(import.meta.url));
const source = readFileSync(join(here, "takeover.js"), "utf8");

function makeHarness({ reply, lastError, throwOnSend, href, configReply, downloadAttr, textContent } = {}) {
  const listeners = {};
  const runtimeMessageListeners = [];
  const sent = [];
  const navigated = [];
  const window = {
    location: { assign: (u) => navigated.push(u) },
    open: (u) => navigated.push("open:" + u),
  };
  const anchor = {
    href: href || "http://127.0.0.1:8899/attachment.pdf",
    textContent: textContent || "",
    getAttribute: (k) => (k === "target" ? "" : (k === "download" && downloadAttr != null ? downloadAttr : "")),
    hasAttribute: (k) => k === "download" && downloadAttr != null,
    closest: (sel) => (sel === "a[href]" || sel === "a" ? anchor : null),
  };
  const document = {
    addEventListener: (type, handler) => { listeners[type] = handler; },
    querySelector: () => null,
  };
  const event = {
    isTrusted: true,
    defaultPrevented: false,
    button: 0,
    ctrlKey: false,
    metaKey: false,
    shiftKey: false,
    altKey: false,
    target: anchor,
    stopPropagation: () => {},
    stopImmediatePropagation: () => {},
    preventDefault: () => { event.defaultPrevented = true; },
  };
  const chrome = {
    runtime: {
      sendMessage: (message, callback) => {
        if (message && message.type === "gannet-config-request") {
          if (configReply && callback) callback(configReply);
          return;
        }
        if (throwOnSend) {
          throw new Error("native messaging unavailable");
        }
        sent.push(message);
        if (callback) callback(reply);
      },
      onMessage: {
        addListener: (fn) => { runtimeMessageListeners.push(fn); },
      },
      lastError: lastError || null,
    },
  };
  const sandbox = {
    window, document, chrome, console,
    location: { href: "http://127.0.0.1:8899/ff0013.html" },
    URL, Node: { TEXT_NODE: 3 },
  };
  sandbox.globalThis = sandbox;
  vm.createContext(sandbox);
  vm.runInContext(source, sandbox, { filename: "takeover.js" });
  return {
    listeners,
    event,
    sent,
    navigated,
    emitMessage: (message) => {
      for (const fn of runtimeMessageListeners) fn(message, {}, () => {});
    },
  };
}

function click(harness) {
  harness.listeners.click(harness.event);
}

let H = makeHarness({ reply: { ok: true } });
click(H);
assert.equal(H.event.defaultPrevented, true, "eligible .pdf click is intercepted");
assert.equal(H.sent.filter((m) => m.type === "gannet-takeover").length, 1, "takeover message sent once");
assert.equal(H.sent.filter((m) => m.type === "gannet-fallback").length, 0, "no fallback marker when host acks ok");
assert.equal(H.navigated.length, 0, "no browser navigation when host acks ok");

H = makeHarness({ reply: { ok: false, error: "Gannet is not running (or its capture pipe is busy)" } });
click(H);
assert.equal(H.event.defaultPrevented, true, "click still intercepted while host fails");
assert.equal(H.sent.filter((m) => m.type === "gannet-takeover").length, 1, "takeover attempted once");
assert.equal(H.sent.filter((m) => m.type === "gannet-fallback").length, 1, "fallback marker emitted exactly once");
assert.deepEqual(H.navigated, ["http://127.0.0.1:8899/attachment.pdf"], "browser fallback navigates after handoff failure");

H = makeHarness({ reply: { ok: false, ignored: true } });
click(H);
assert.equal(H.sent.filter((m) => m.type === "gannet-takeover").length, 1, "takeover attempted for ignored reply");
assert.equal(H.sent.filter((m) => m.type === "gannet-fallback").length, 0, "ignored capture does not mark fallback");
assert.deepEqual(H.navigated, ["http://127.0.0.1:8899/attachment.pdf"], "ignored capture navigates without the fallback marker");

H = makeHarness({ throwOnSend: true });
click(H);
assert.equal(H.sent.filter((m) => m.type === "gannet-takeover").length, 0, "throwing host cannot emit takeover (it throws first)");
assert.equal(H.navigated.length, 1, "exception path still falls back to browser navigation");

H = makeHarness({ reply: { ok: true }, href: "http://127.0.0.1:8899/logo.svg" });
click(H);
assert.equal(H.event.defaultPrevented, true, "eligible .svg click is intercepted");
assert.equal(H.sent.filter((m) => m.type === "gannet-takeover").length, 1, "svg takeover message sent once");

// Session override from initial config excludes matching host and subdomain
H = makeHarness({
  reply: { ok: true },
  href: "https://cdn.temp.example.com/archive.zip",
  configReply: { ok: true, sessionBrowserSites: ["temp.example.com"] },
});
click(H);
assert.equal(H.event.defaultPrevented, false, "session override leaves click to the browser");
assert.equal(H.sent.filter((m) => m.type === "gannet-takeover").length, 0, "session override sends no takeover");

// gannet-session-sites-changed updates exclusion dynamically
H = makeHarness({ reply: { ok: true }, href: "https://docs.example.com/file.pdf" });
H.emitMessage({ type: "gannet-session-sites-changed", sites: ["example.com"] });
click(H);
assert.equal(H.event.defaultPrevented, false, "dynamic session override excludes click");
assert.equal(H.sent.length, 0, "dynamic session override sends no message");
H.emitMessage({ type: "gannet-session-sites-changed", sites: [] });
click(H);
assert.equal(H.event.defaultPrevented, true, "clearing session override restores interception");
assert.equal(H.sent.filter((m) => m.type === "gannet-takeover").length, 1, "cleared session override sends takeover");

// Prevent (Alt) click on downloadable link sends gannet-fallback without intercepting
H = makeHarness({ reply: { ok: true }, href: "https://example.com/report.pdf" });
H.event.altKey = true;
click(H);
assert.equal(H.event.defaultPrevented, false, "Alt-click does not prevent default navigation");
assert.deepEqual(JSON.parse(JSON.stringify(H.sent)), [{ type: "gannet-fallback", url: "https://example.com/report.pdf" }], "Alt-click on downloadable link sends gannet-fallback");

// Prevent (Alt) click on anchor with download attribute also sends gannet-fallback
H = makeHarness({ reply: { ok: true }, href: "https://example.com/export", downloadAttr: "" });
H.event.altKey = true;
click(H);
assert.equal(H.event.defaultPrevented, false, "Alt-click on download-attribute link does not prevent default");
assert.deepEqual(JSON.parse(JSON.stringify(H.sent)), [{ type: "gannet-fallback", url: "https://example.com/export" }], "Alt-click on download-attribute link sends gannet-fallback");

// Prevent (Alt) click on non-downloadable link sends nothing
H = makeHarness({ reply: { ok: true }, href: "https://example.com/about" });
H.event.altKey = true;
click(H);
assert.equal(H.event.defaultPrevented, false, "Alt-click on plain page link does not prevent default");
assert.equal(H.sent.length, 0, "Alt-click on non-downloadable link sends no fallback");

console.log("takeover.test.mjs: all handoff, session override, and prevent-key scenarios pass");
