// Gannet media panel policy: pure helpers shared by the content script and the
// headless harness. Loaded as a classic script before media.js; no DOM and no
// extension API access, so the rules can be tested under node:vm.
(function (root) {
  "use strict";

  var DEFAULT_MIN_SIZE_MB = 1;
  var MAX_MIN_SIZE_MB = 10240;
  var BYTES_PER_MB = 1024 * 1024;

  function normalizeMinSizeMb(value) {
    if (value === null || value === undefined || value === "") return DEFAULT_MIN_SIZE_MB;
    var number = Number(value);
    if (!Number.isFinite(number)) return DEFAULT_MIN_SIZE_MB;
    return Math.min(MAX_MIN_SIZE_MB, Math.max(0, Math.round(number)));
  }

  function normalizeAllowTs(value) {
    return value !== false;
  }

  // Only progressive panel candidates are eligible. HLS/DASH manifest rows keep
  // their stream marker and are never removed by the TS preference; an HLS
  // transport stream is delivered as MP4 instead (labelled by the measurement).
  function isDirectTsCandidate(candidate) {
    if (!candidate || typeof candidate !== "object") return false;
    var stream = typeof candidate.stream === "string" ? candidate.stream.trim().toLowerCase() : "";
    if (stream) return false;
    var url = typeof candidate.url === "string" ? candidate.url : "";
    if (!url) return false;
    try {
      return /\.ts$/i.test(new URL(url).pathname);
    } catch (_) {
      return /^[^?#]*\.ts(?:[?#]|$)/i.test(url);
    }
  }

  // Returns a copy so callers can never mutate the live candidate list by
  // filtering it. Explicit intakes bypass this helper entirely.
  function filterCandidates(candidates, allowTs) {
    if (!Array.isArray(candidates)) return [];
    if (normalizeAllowTs(allowTs)) return candidates.slice();
    return candidates.filter(function (candidate) {
      return !isDirectTsCandidate(candidate);
    });
  }

  // Suppress only when every candidate has a known size strictly below the
  // threshold. An unknown size (missing, 0, non-numeric) keeps the panel
  // visible so a failed probe never hides a real stream.
  function panelSuppressed(candidates, minSizeMb) {
    if (!Array.isArray(candidates) || candidates.length === 0) return false;
    var threshold = normalizeMinSizeMb(minSizeMb);
    if (threshold <= 0) return false;
    var limit = threshold * BYTES_PER_MB;
    return candidates.every(function (candidate) {
      var size = candidate && Number(candidate.size);
      return Number.isFinite(size) && size > 0 && size < limit;
    });
  }

  // HLS rows follow the container the host measured; until a measurement lands
  // the row stays MP4. TS is only a label when the user allows TS output.
  function containerLabel(measuredContainer, allowTs) {
    var container = typeof measuredContainer === "string"
      ? measuredContainer.trim().toLowerCase()
      : "";
    return container === "ts" && normalizeAllowTs(allowTs) ? "TS" : "MP4";
  }

  function containerExtension(label) {
    return String(label).toUpperCase() === "TS" ? ".ts" : ".mp4";
  }

  // HLS delivery format: a variant with its own audio rendition is muxed into
  // MP4, so only a video-only transport stream can stay TS. Unknown container
  // (no measurement yet) stays MP4 until the host answers.
  function hlsContainerLabel(measuredContainer, allowTs, hasSeparateAudio) {
    return containerLabel(hasSeparateAudio ? "mp4" : measuredContainer, allowTs);
  }

  var api = {
    DEFAULT_MIN_SIZE_MB: DEFAULT_MIN_SIZE_MB,
    MAX_MIN_SIZE_MB: MAX_MIN_SIZE_MB,
    BYTES_PER_MB: BYTES_PER_MB,
    normalizeMinSizeMb: normalizeMinSizeMb,
    normalizeAllowTs: normalizeAllowTs,
    isDirectTsCandidate: isDirectTsCandidate,
    filterCandidates: filterCandidates,
    panelSuppressed: panelSuppressed,
    containerLabel: containerLabel,
    containerExtension: containerExtension,
    hlsContainerLabel: hlsContainerLabel
  };

  if (typeof module !== "undefined" && module.exports) module.exports = api;
  root.ReadmMediaPolicy = api;
})(typeof globalThis !== "undefined" ? globalThis : this);
