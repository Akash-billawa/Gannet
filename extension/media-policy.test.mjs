import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const source = readFileSync(join(here, "media-policy.js"), "utf8");
const sandbox = { URL };
vm.createContext(sandbox);
vm.runInContext(source, sandbox, { filename: "media-policy.js" });
const policy = sandbox.ReadmMediaPolicy;

let checks = 0;
function check(condition, message) {
  assert.ok(condition, message);
  checks++;
}
function equal(actual, expected, message) {
  assert.deepEqual(actual, expected, message);
  checks++;
}

// --- minimum panel size -----------------------------------------------------
equal(policy.normalizeMinSizeMb(undefined), 1, "missing minimum defaults to 1 MB");
equal(policy.normalizeMinSizeMb(null), 1, "null minimum defaults to 1 MB");
equal(policy.normalizeMinSizeMb(""), 1, "empty minimum defaults to 1 MB");
equal(policy.normalizeMinSizeMb("nope"), 1, "non-numeric minimum defaults to 1 MB");
equal(policy.normalizeMinSizeMb(0), 0, "0 disables the rule");
equal(policy.normalizeMinSizeMb(-5), 0, "negative minimum clamps to 0");
equal(policy.normalizeMinSizeMb(20000), 10240, "large minimum clamps to 10240");
equal(policy.normalizeMinSizeMb("7"), 7, "numeric string is accepted");
equal(policy.normalizeMinSizeMb(3.6), 4, "fractional minimum rounds");
equal(policy.normalizeAllowTs(undefined), true, "TS is allowed by default");
equal(policy.normalizeAllowTs(true), true, "TS on stays on");
equal(policy.normalizeAllowTs(false), false, "TS off stays off");

// --- direct .ts filter ------------------------------------------------------
const ts = { url: "https://cdn.test/ads/promo.TS?token=1", stream: "", size: 1000 };
const mp4 = { url: "https://cdn.test/movie.mp4", stream: "", size: 2000 };
const hlsTs = { url: "https://cdn.test/hls/index.m3u8", stream: "hls", size: 3000 };
const blob = { url: "blob:https://cdn.test/1234", stream: "" };
check(policy.isDirectTsCandidate(ts), "uppercase .TS with query string is direct TS");
check(!policy.isDirectTsCandidate(mp4), "mp4 is not direct TS");
check(!policy.isDirectTsCandidate(hlsTs), "HLS manifest row is never direct TS");
check(!policy.isDirectTsCandidate(blob), "blob URL is not direct TS");
check(!policy.isDirectTsCandidate(null), "null candidate is not direct TS");

const all = [ts, mp4, hlsTs];
const kept = policy.filterCandidates(all, true);
equal(kept.length, 3, "TS allowed keeps every candidate");
const filtered = policy.filterCandidates(all, false);
equal(filtered.map((c) => c.url), [mp4.url, hlsTs.url], "TS disabled removes only the direct TS row");
equal(all.length, 3, "filtering never mutates the live candidate list");
equal(policy.filterCandidates([ts], false).length, 0, "TS disabled empties a direct-only list");

// --- panel suppression gate -------------------------------------------------
const mb = policy.BYTES_PER_MB;
check(!policy.panelSuppressed([], 1), "empty panel is not suppressed by size");
check(!policy.panelSuppressed([{ size: 0 }], 1), "unknown size keeps the panel visible");
check(policy.panelSuppressed([{ size: 100 }], 1), "100 bytes is known and below 1 MB");
check(policy.panelSuppressed([{ size: 1 }], 1) === true, "1 byte is below 1 MB");
check(policy.panelSuppressed([{ size: mb }], 1) === false, "exactly the threshold is not below it");
check(policy.panelSuppressed([{ size: mb * 2 }], 1) === false, "above the threshold is not suppressed");
check(!policy.panelSuppressed([{ size: 1 }, { size: 0 }], 1), "one unknown size keeps the panel visible");
check(!policy.panelSuppressed([{ size: 1 }, { size: mb * 2 }], 1), "one large candidate keeps the panel visible");
check(!policy.panelSuppressed([{ size: 1 }], 0), "0 always shows the panel");
check(policy.panelSuppressed([{ size: 1 }, { size: 2 }], 1), "all known small candidates suppress the panel");
check(policy.panelSuppressed([{ size: 1 }], "2"), "numeric threshold string works");

// --- HLS container label ----------------------------------------------------
equal(policy.containerLabel("ts", true), "TS", "measured TS with TS allowed is labelled TS");
equal(policy.containerLabel("ts", false), "MP4", "measured TS with TS disabled is labelled MP4");
equal(policy.containerLabel("mp4", true), "MP4", "fragmented MP4 stays MP4");
equal(policy.containerLabel("", true), "MP4", "unknown container stays MP4 until measured");
equal(policy.containerLabel(undefined, true), "MP4", "missing container stays MP4");
equal(policy.containerExtension("TS"), ".ts", "TS label maps to .ts");
equal(policy.containerExtension("MP4"), ".mp4", "MP4 label maps to .mp4");

// --- HLS delivered container ------------------------------------------------
equal(policy.hlsContainerLabel("ts", true, false), "TS", "video-only TS stays TS when allowed");
equal(policy.hlsContainerLabel("ts", true, true), "MP4", "separate audio rendition is muxed to MP4");
equal(policy.hlsContainerLabel("ts", false, false), "MP4", "TS disabled remuxes video-only TS");
equal(policy.hlsContainerLabel("mp4", true, false), "MP4", "fragmented MP4 is always MP4");
equal(policy.hlsContainerLabel("", true, false), "MP4", "unmeasured HLS starts as MP4");
equal(policy.containerExtension(policy.hlsContainerLabel("ts", true, false)), ".ts", "TS row saves as .ts");
equal(policy.containerExtension(policy.hlsContainerLabel("ts", false, false)), ".mp4", "remuxed row saves as .mp4");

// --- explicit intakes stay outside the filter ------------------------------
const background = readFileSync(join(here, "background.js"), "utf8");
const media = readFileSync(join(here, "media.js"), "utf8");
const manifest = JSON.parse(readFileSync(join(here, "manifest.json"), "utf8"));
check(!/ReadmMediaPolicy|filterCandidates|isDirectTsCandidate/.test(background),
  "background intake paths never reference the panel filter");
check(/function panelCandidatesFor\(/.test(media), "media panel applies the policy through one helper");
check(media.includes("hlsContainerLabel("), "HLS rows use the delivered-container helper");
check(media.includes("container: typeof resp.container"), "measured container is stored with the size");
check(background.includes("mediaPanelAllowTs") && background.includes("mediaPanelMinSizeMb"),
  "background caches and serves both media policy fields");

// --- background policy normalization ---------------------------------------
const policySource = /const DEFAULT_MEDIA_MIN_SIZE_MB = 1;[\s\S]*?function normalizeMediaAllowTs\(raw\) \{[\s\S]*?\n\}/.exec(background);
check(Boolean(policySource), "background policy normalizers are discoverable");
const bgSandbox = {};
vm.runInNewContext(
  policySource[0] + "\nthis.__min = normalizeMediaMinSizeMb; this.__allow = normalizeMediaAllowTs;",
  bgSandbox,
  { filename: "background-policy.js" }
);
equal(bgSandbox.__min(undefined), 1, "background defaults a missing minimum to 1 MB");
equal(bgSandbox.__min("nope"), 1, "background defaults malformed input to 1 MB");
equal(bgSandbox.__min(0), 0, "background keeps 0 as always-show");
equal(bgSandbox.__min(-3), 0, "background clamps negative minimum to 0");
equal(bgSandbox.__min(20000), 10240, "background clamps high minimum to 10240");
equal(bgSandbox.__min(4.6), 5, "background rounds fractional minimum");
equal(bgSandbox.__allow(undefined), true, "background defaults TS to allowed");
equal(bgSandbox.__allow(false), false, "background keeps TS disabled");
check(/const CAPTURE_RULES_TTL_MS = 60000;/.test(background), "policy cache keeps the 60 s TTL");
check(/mediaPanelMinSizeMb: rules\.mediaPanelMinSizeMb/.test(background), "gannet-streams returns the minimum");
check(/mediaPanelAllowTs: rules\.mediaPanelAllowTs/.test(background), "gannet-streams returns the TS flag");
check(/mediaPanelMinSizeMb: next\.mediaPanelMinSizeMb/.test(background), "policy is persisted with the capture rules");

const mediaScript = manifest.content_scripts.find((entry) => entry.js.includes("media.js"));
equal(mediaScript.js, ["media-policy.js", "media.js"], "policy helpers load before media.js");
equal(manifest.version, "1.0.0", "connector version tracks the panel policy release");

console.log(`media-policy: ${checks} checks passed`);
