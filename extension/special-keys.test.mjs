import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const source = readFileSync(join(here, "special-keys.js"), "utf8");
const sandbox = {};
vm.createContext(sandbox);
vm.runInContext(source, sandbox, { filename: "special-keys.js" });
const keys = sandbox.ReadmSpecialKeys;

let checks = 0;
function equal(actual, expected, message) {
  assert.equal(JSON.stringify(actual), JSON.stringify(expected), message);
  checks++;
}
function ok(value, message) {
  assert.ok(value, message);
  checks++;
}

// --- normalization -----------------------------------------------------------
equal(keys.normalize("Ctrl"), "ctrl", "Ctrl normalizes");
equal(keys.normalize(" control "), "ctrl", "Control aliases");
equal(keys.normalize("cmd"), "ctrl", "Cmd aliases");
equal(keys.normalize("META"), "ctrl", "Meta aliases");
equal(keys.normalize("win"), "ctrl", "Win aliases");
equal(keys.normalize(" Shift "), "shift", "Shift normalizes");
equal(keys.normalize("option"), "alt", "Option aliases");
equal(keys.normalize(null), "none", "null becomes none");
equal(keys.normalize(""), "none", "empty becomes none");
equal(keys.normalize("off"), "none", "off becomes none");
equal(keys.normalize("bogus"), "none", "unknown becomes none");

// --- resolution / conflict rule ------------------------------------------------
equal(keys.resolve("CTRL", "alt"), { force: "ctrl", prevent: "alt" }, "distinct pair kept");
equal(keys.resolve("shift", "Shift"), { force: "shift", prevent: "none" }, "force wins conflicts");
equal(keys.resolve("none", "none"), { force: "none", prevent: "none" }, "both off allowed");
ok(keys.isValidConfig("ctrl", "alt"), "distinct is valid");
ok(keys.isValidConfig("none", "none"), "none/none is valid");
ok(!keys.isValidConfig("alt", "ALT"), "equal keys invalid");

// --- decision ------------------------------------------------------------------
const forceCtrl = { ctrl: true, shift: false, alt: false };
const preventAlt = { ctrl: false, shift: false, alt: true };
equal(keys.decide(preventAlt, "ctrl", "alt"), "prevent", "prevent key matches");
equal(keys.decide(forceCtrl, "ctrl", "alt"), "force", "force key matches");
equal(keys.decide({ ctrl: true, shift: false, alt: true }, "ctrl", "alt"), "prevent", "prevent beats force");
equal(keys.decide({ ctrl: false, shift: true, alt: false }, "ctrl", "alt"), "default", "unrelated key yields default");
equal(keys.decide({ ctrl: true, shift: false, alt: false }, "shift", "none"), "default", "old force key no longer matches");
equal(keys.decide({ ctrl: false, shift: true, alt: false }, "SHIFT", "none"), "force", "shifted force works");
equal(keys.decide({ ctrl: true, shift: false, alt: false }, "none", "none"), "default", "all off is default");
equal(keys.decide({ ctrl: false, shift: false, alt: true }, "ctrl", "none"), "default", "prevent off ignores alt");

console.log(`special-keys: ${checks} checks passed`);
