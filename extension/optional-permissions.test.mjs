import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const bgSource = readFileSync(join(here, "background.js"), "utf8");

function makeSandbox(granted) {
  const calls = { cookieGets: 0, storageWrites: [], permissionRequests: [] };
  const sandbox = {
    URL, TextEncoder, console, Date, Math, parseInt, Number, String,
    Set, Map, Array, RegExp, decodeURIComponent, encodeURIComponent,
    setTimeout: () => 0, clearTimeout: () => 0,
    setInterval: () => 0, clearInterval: () => 0,
    MutationObserver: class { observe() {} disconnect() {} },
    navigator: { userAgent: "Gannet-test" },
    calls,
    chrome: {
      runtime: {
        onMessage: { addListener: () => {} }, onInstalled: { addListener: () => {} },
        onStartup: { addListener: () => {} }, onConnect: { addListener: () => {} },
        sendMessage: () => {}, sendNativeMessage: () => {}, getURL: () => "chrome-extension://test/"
      },
      permissions: {
        contains: async () => granted,
        request: async (req) => { calls.permissionRequests.push(req); return granted; }
      },
      storage: {
        local: {
          get: async () => ({}),
          set: async (data) => { calls.storageWrites.push(data); }
        }
      },
      downloads: {
        search: async () => [], cancel: async () => {}, erase: async () => {},
        onCreated: { addListener: () => {} }, onChanged: { addListener: () => {} }
      },
      contextMenus: {
        removeAll: (cb) => cb && cb(), create: () => {}, onClicked: { addListener: () => {} }
      },
      webRequest: {
        onBeforeRequest: { addListener: () => {} }, onHeadersReceived: { addListener: () => {} },
        onCompleted: { addListener: () => {} }, onErrorOccurred: { addListener: () => {} }
      },
      action: {
        setBadgeText: () => {}, setBadgeBackgroundColor: () => {}, onClicked: { addListener: () => {} }
      },
      tabs: { query: async () => [], onUpdated: { addListener: () => {} }, onRemoved: { addListener: () => {} } },
      cookies: {
        getAll: async () => { calls.cookieGets++; return [{ name: "sid", value: "secret-token" }]; }
      }
    }
  };
  vm.createContext(sandbox);
  vm.runInContext(bgSource, sandbox, { filename: "background.js" });
  return sandbox;
}

{
  const sandbox = makeSandbox(false);
  const result = await sandbox.captureAuth("https://cdn.test/file.bin");
  assert.equal(result.cookies.length, 0);
  assert.equal(sandbox.calls.cookieGets, 0, "cookies must not be read without optional permission");
  assert.equal(await sandbox.requestAuthCapturePermission(), false);
}

{
  const sandbox = makeSandbox(true);
  const result = await sandbox.captureAuth("https://cdn.test/file.bin");
  assert.equal(result.cookies.length, 1);
  assert.equal(sandbox.calls.cookieGets, 1);
  assert.equal(await sandbox.requestAuthCapturePermission(), true);
  assert.ok(sandbox.calls.storageWrites.every((w) => JSON.stringify(w).indexOf("secret-token") === -1),
    "cookies must never be written to browser storage");
}
