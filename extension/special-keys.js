// Gannet special keys: the click-modifier policy shared by content scripts.
// Pure and host-independent so the rule can be tested under node and used
// without an extension API. Options > General > Keys chooses:
//   Ctrl (Cmd) forces a download, Alt lets the browser keep it by default.
// Both actions may be switched off (None). Prevent wins when both match.
(function (root) {
  "use strict";

  var NONE = "none";
  var CTRL = "ctrl";
  var SHIFT = "shift";
  var ALT = "alt";
  var DEFAULT_FORCE = CTRL;
  var DEFAULT_PREVENT = ALT;

  function normalize(raw) {
    var value = String(raw == null ? "" : raw).trim().toLowerCase();
    switch (value) {
      case "":
      case "none":
      case "off":
      case "disabled":
        return NONE;
      case "ctrl":
      case "control":
      case "ctl":
      case "cmd":
      case "command":
      case "meta":
      case "win":
        return CTRL;
      case "shift":
        return SHIFT;
      case "alt":
      case "option":
      case "opt":
        return ALT;
      default:
        return NONE;
    }
  }

  function resolve(forceRaw, preventRaw) {
    var force = normalize(forceRaw);
    var prevent = normalize(preventRaw);
    if (force === prevent && force !== NONE) prevent = NONE;
    return { force: force, prevent: prevent };
  }

  function isValidConfig(forceRaw, preventRaw) {
    var force = normalize(forceRaw);
    var prevent = normalize(preventRaw);
    return force !== prevent || force === NONE;
  }

  function matches(key, modifiers) {
    var wanted = normalize(key);
    if (wanted === CTRL) return !!modifiers.ctrl;
    if (wanted === SHIFT) return !!modifiers.shift;
    if (wanted === ALT) return !!modifiers.alt;
    return false;
  }

  // modifiers = { ctrl: ctrlKey||metaKey, shift: shiftKey, alt: altKey }
  function decide(modifiers, forceKey, preventKey) {
    var resolved = resolve(forceKey == null ? DEFAULT_FORCE : forceKey,
                           preventKey == null ? DEFAULT_PREVENT : preventKey);
    if (matches(resolved.prevent, modifiers)) return "prevent";
    if (matches(resolved.force, modifiers)) return "force";
    return "default";
  }

  var api = {
    NONE_KEY: NONE,
    CTRL_KEY: CTRL,
    SHIFT_KEY: SHIFT,
    ALT_KEY: ALT,
    DEFAULT_FORCE: DEFAULT_FORCE,
    DEFAULT_PREVENT: DEFAULT_PREVENT,
    normalize: normalize,
    resolve: resolve,
    isValidConfig: isValidConfig,
    matches: matches,
    decide: decide
  };

  if (typeof module !== "undefined" && module.exports) module.exports = api;
  root.ReadmSpecialKeys = api;
})(typeof globalThis !== "undefined" ? globalThis : this);
