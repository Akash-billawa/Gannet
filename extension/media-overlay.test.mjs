import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const mediaSource = readFileSync(join(here, "media.js"), "utf8").replace(/\r\n/g, "\n");

function makeDomEnv({
  href = "https://example.com/watch",
  hostname = "example.com",
  pathname = "/watch",
  docTitle = "Sample Page",
  ogTitle = "",
  videos = []
} = {}) {
  function matchSimpleSelector(el, sel) {
    if (!el || !sel) return false;
    const parts = sel.split(",").map((s) => s.trim()).filter(Boolean);
    return parts.some((part) => {
      if (part.startsWith(".")) {
        const cls = part.slice(1).split(".")[0];
        return el.classList.contains(cls);
      }
      if (part === "button") return el.tagName === "BUTTON";
      return el.tagName.toLowerCase() === part.toLowerCase();
    });
  }

  function createEl(tag) {
    const attrs = new Map();
    const listeners = new Map();
    const classes = new Set();
    let _innerHTML = "";
    let _textContent = "";

    const el = {
      tagName: String(tag || "div").toUpperCase(),
      style: {},
      dataset: {},
      children: [],
      parentNode: null,
      tabIndex: -1,
      title: "",
      type: "",
      get className() {
        return Array.from(classes).join(" ");
      },
      set className(val) {
        classes.clear();
        String(val || "").split(/\s+/).filter(Boolean).forEach((c) => classes.add(c));
      },
      classList: {
        add: (...names) => names.forEach((n) => classes.add(n)),
        remove: (...names) => names.forEach((n) => classes.delete(n)),
        contains: (n) => classes.has(n),
        toggle: (n, force) => {
          if (force === undefined) {
            if (classes.has(n)) { classes.delete(n); return false; }
            classes.add(n); return true;
          }
          if (force) classes.add(n); else classes.delete(n);
          return Boolean(force);
        }
      },
      get innerHTML() {
        return _innerHTML;
      },
      set innerHTML(val) {
        _innerHTML = String(val || "");
      },
      get textContent() {
        if (this.children.length) {
          return this.children.map((c) => c.textContent || "").join("");
        }
        return _textContent;
      },
      set textContent(val) {
        this.children.length = 0;
        _textContent = String(val ?? "");
      },
      setAttribute: (k, v) => {
        attrs.set(k, String(v));
      },
      getAttribute: (k) => (attrs.has(k) ? attrs.get(k) : null),
      hasAttribute: (k) => attrs.has(k),
      removeAttribute: (k) => {
        attrs.delete(k);
      },
      appendChild(child) {
        if (child) {
          child.parentNode = this;
          this.children.push(child);
        }
        return child;
      },
      append(...nodes) {
        nodes.forEach((n) => this.appendChild(n));
      },
      removeChild(child) {
        const idx = this.children.indexOf(child);
        if (idx >= 0) this.children.splice(idx, 1);
        return child;
      },
      replaceChildren(...nodes) {
        this.children.length = 0;
        nodes.forEach((n) => this.appendChild(n));
      },
      addEventListener(type, fn) {
        if (!listeners.has(type)) listeners.set(type, []);
        listeners.get(type).push(fn);
      },
      removeEventListener(type, fn) {
        const list = listeners.get(type);
        if (!list) return;
        const idx = list.indexOf(fn);
        if (idx >= 0) list.splice(idx, 1);
      },
      dispatchEvent(ev) {
        const event = ev || {};
        if (!event.target) event.target = this;
        event.stopPropagation = event.stopPropagation || (() => {});
        event.preventDefault = event.preventDefault || (() => {});
        const list = listeners.get(event.type) || [];
        for (const fn of [...list]) fn(event);
        return true;
      },
      click() {
        this.dispatchEvent({ type: "click", target: this });
      },
      closest(sel) {
        let cur = this;
        while (cur) {
          if (matchSimpleSelector(cur, sel)) return cur;
          cur = cur.parentNode;
        }
        return null;
      },
      querySelectorAll(sel) {
        const out = [];
        const walk = (node) => {
          for (const ch of node.children || []) {
            if (matchSimpleSelector(ch, sel)) out.push(ch);
            walk(ch);
          }
        };
        walk(this);
        return out;
      },
      querySelector(sel) {
        return this.querySelectorAll(sel)[0] || null;
      },
      getBoundingClientRect: () => ({ left: 0, top: 0, right: 640, bottom: 360, width: 640, height: 360 }),
      attachShadow() {
        this.shadowRoot = createEl("shadow");
        return this.shadowRoot;
      }
    };
    return el;
  }

  const sentPayloads = [];
  const scheduledTimeouts = [];
  const docEl = createEl("html");
  const bodyEl = createEl("body");
  const ogMeta = ogTitle
    ? { getAttribute: (k) => (k === "content" ? ogTitle : null) }
    : null;

  const sandbox = {
    URL,
    URLSearchParams,
    Intl,
    console,
    Set,
    Map,
    Array,
    Object,
    RegExp,
    String,
    Number,
    Math,
    parseInt,
    parseFloat,
    isNaN,
    Date,
    Promise,
    decodeURIComponent,
    encodeURIComponent,
    setInterval: () => 0,
    clearInterval: () => 0,
    setTimeout: (fn, ms) => {
      scheduledTimeouts.push({ fn, ms });
      return scheduledTimeouts.length;
    },
    clearTimeout: () => {},
    requestAnimationFrame: () => 0,
    MutationObserver: class { constructor() {} observe() {} disconnect() {} },
    location: { href, hostname, pathname },
    document: {
      title: docTitle,
      readyState: "complete",
      documentElement: docEl,
      body: bodyEl,
      createElement: createEl,
      addEventListener: () => {},
      querySelector: (sel) => {
        if (sel === 'meta[property="og:title"]' && ogMeta) return ogMeta;
        if (sel === "video") return videos[0] || null;
        return null;
      },
      querySelectorAll: (sel) => (sel === "video" ? videos : [])
    },
    ReadmMediaPolicy: {
      filterCandidates: (list) => list,
      panelSuppressed: () => false,
      normalizeMinSizeMb: () => 1,
      normalizeAllowTs: () => true,
      hlsContainerLabel: () => "MP4",
      containerExtension: (l) => (l === "TS" ? ".ts" : ".mp4")
    },
    chrome: {
      runtime: {
        id: "test-ext",
        lastError: null,
        sendMessage: (msg, cb) => {
          if (msg && msg.type === "gannet-media") {
            sentPayloads.push(msg);
            cb?.({ ok: true });
          } else if (msg && msg.type === "gannet-streams") {
            cb?.({ items: [] });
          }
        }
      }
    }
  };
  sandbox.innerWidth = 1280;
  sandbox.innerHeight = 720;
  sandbox.addEventListener = () => {};
  sandbox.globalThis = sandbox;
  sandbox.window = sandbox;

  vm.createContext(sandbox);
  vm.runInContext(mediaSource, sandbox, { filename: "media.js" });

  return {
    sandbox,
    testApi: sandbox.__gannetMediaTest,
    mediaApi: sandbox.__gannetMedia,
    sentPayloads,
    scheduledTimeouts,
    createEl
  };
}

let checks = 0;
function equal(actual, expected, desc) {
  assert.equal(actual, expected, desc);
  checks++;
}
function toHost(v) {
  if (Array.isArray(v)) return Array.from(v, toHost);
  if (v && typeof v === "object") {
    const out = {};
    for (const k of Object.keys(v)) out[k] = toHost(v[k]);
    return out;
  }
  return v;
}
function deepEqual(actual, expected, desc) {
  assert.deepEqual(toHost(actual), expected, desc);
  checks++;
}
function ok(cond, desc) {
  assert.ok(cond, desc);
  checks++;
}

const env = makeDomEnv({
  href: "https://x.com/user/status/12345",
  hostname: "x.com",
  pathname: "/user/status/12345",
  docTitle: "Likithha (@handle) on X",
  ogTitle: "SpaceX Starship Fifth Flight Test"
});
const {
  formatFileSize,
  formatBytes,
  formatClockDuration,
  resolveMediaDisplayName,
  buildStreamViewModel,
  groupStreamsForPanel,
  pillHintFromGroups,
  deriveQuality
} = env.testApi;

// 1. formatFileSize & formatBytes
equal(formatFileSize(0), "", "0 bytes -> empty");
equal(formatFileSize(-5), "", "negative bytes -> empty");
equal(formatFileSize(NaN), "", "NaN -> empty");
equal(formatFileSize(undefined), "", "undefined -> empty");
equal(formatFileSize(Infinity), "", "Infinity -> empty");
equal(formatFileSize(512), "512 B", "512 bytes -> 512 B");
equal(formatFileSize(1024), "1 KB", "1024 bytes -> 1 KB");
equal(formatFileSize(1536), "1.5 KB", "1536 bytes -> 1.5 KB");
equal(formatFileSize(842 * 1024), "842 KB", "842*1024 -> 842 KB");
ok(/^\d+(\.\d+)? MB$/.test(formatFileSize(14800000)), "14.8M range -> MB format");
equal(formatFileSize(14.1 * 1024 * 1024), "14.1 MB", "14.1 MiB -> 14.1 MB (1 decimal >=10)");
equal(formatFileSize(1.27 * 1024 ** 3), "1.27 GB", "1.27 GiB -> 1.27 GB (2 decimals <10)");
equal(formatFileSize(5 * 1024 ** 4), "5 TB", "5 TiB -> 5 TB");
equal(formatFileSize(2.5 * 1024 ** 5), "2.5 PB", "2.5 PiB -> 2.5 PB");
equal(formatBytes(1536), "1.5 KB", "formatBytes delegates to formatFileSize");
equal(formatBytes(0), "", "formatBytes preserves empty contract on 0");

// 2. formatClockDuration
equal(formatClockDuration(134), "02:14", "134s -> 02:14");
equal(formatClockDuration(45), "00:45", "45s -> 00:45");
equal(formatClockDuration(3725), "1:02:05", "3725s -> 1:02:05");
equal(formatClockDuration(0), "", "0s -> empty");
equal(formatClockDuration(-10), "", "-10s -> empty");
equal(formatClockDuration(NaN), "", "NaN -> empty");

// 3. resolveMediaDisplayName
equal(
  resolveMediaDisplayName({
    name: "Likithha (@handle) on X MP4 file [Video + Audio]",
    downloadFileName: "instagram_outage_explained.mp4",
    url: "https://video.twimg.com/ext_tw_video/123/clip.mp4"
  }),
  "instagram_outage_explained",
  "Rejects username-post title and uses downloadFileName base"
);
equal(
  resolveMediaDisplayName({
    downloadFileName: "My Cool Clip - 720p HD.mp4",
    name: "Other"
  }),
  "My Cool Clip",
  "Strips trailing quality suffix from downloadFileName"
);
equal(
  resolveMediaDisplayName({
    name: "Rocket Launch Highlights MP4 file [Video + Audio]",
    url: "https://cdn.example.com/v.mp4"
  }),
  "Rocket Launch Highlights",
  "Falls back to itemTitleText when downloadFileName absent"
);
equal(
  resolveMediaDisplayName({
    name: "video",
    url: "https://cdn.example.com/hls/master.m3u8"
  }),
  "Video",
  "Rejects generic 'video' and falls back to Video"
);
equal(
  resolveMediaDisplayName({
    name: "stream",
    mediaType: "audio",
    url: "https://cdn.example.com/audio"
  }),
  "Audio",
  "Falls back to Audio for audio-only items"
);
equal(
  resolveMediaDisplayName(
    { name: "Likithha (@handle) on X", url: "https://x.com/video" },
    { getAttribute: () => "", closest: () => null }
  ),
  "SpaceX Starship Fifth Flight Test",
  "Accepts og:title via getMediaTitle when videoEl provided and username-post rejected"
);
equal(
  resolveMediaDisplayName(
    { name: "Likithha (@handle) on X", url: "https://x.com/video" },
    { getAttribute: () => "" }
  ),
  "Video",
  "Rejects getMediaTitle document.title fallback when it matches username-post pattern"
);

// 4. buildStreamViewModel
{
  const dashAv = buildStreamViewModel({
    key: "dash:720",
    name: "Launch MP4 file, 02:14, quality 720p HD, ≈ 14.1 MB [Video + Audio]",
    quality: "720p HD",
    format: "MP4",
    mediaType: "both",
    kind: "video",
    size: 14.1 * 1024 * 1024,
    fps: 60,
    codecs: "avc1.64001f, mp4a.40.2"
  });
  equal(dashAv.iconKind, "av", "DASH AV item has iconKind av");
  equal(dashAv.qualityLabel, "720p HD", "qualityLabel keeps 720p HD");
  equal(dashAv.formatLabel, "MP4", "formatLabel has no 'file' word");
  equal(dashAv.typeLabel, "Video + Audio", "typeLabel is Video + Audio");
  equal(dashAv.typeCls, "av", "typeCls is av");
  deepEqual(dashAv.specs, ["60fps", "H.264"], "specs includes fps and mapped codec");
  equal(dashAv.sizeLabel, "14.1 MB", "sizeLabel formatted");
  equal(dashAv.estimated, true, "estimated flag set when approx marker present");
  equal(dashAv.ariaLabel, "720p HD, MP4, Video + Audio, 14.1 MB", "ariaLabel matches contract");

  const audioVm = buildStreamViewModel({
    key: "aud:1",
    name: "Track - 128 kbps (M4A) [Audio only]",
    quality: "128 kbps",
    format: "M4A",
    mediaType: "audio",
    kind: "music",
    size: 3 * 1024 * 1024,
    codecs: "mp4a.40.2"
  });
  equal(audioVm.iconKind, "audio", "audio item iconKind");
  equal(audioVm.qualityLabel, "128 kbps", "audio item qualityLabel");
  equal(audioVm.typeLabel, "Audio Only", "audio item typeLabel");
  equal(audioVm.typeCls, "audio", "audio item typeCls");
  deepEqual(audioVm.specs, ["AAC"], "audio codec mapped to AAC");
  equal(audioVm.estimated, false, "non-approx item has estimated=false");

  const videoOnlyVm = buildStreamViewModel({
    key: "vid:1080",
    name: "Clip - 1080p HD (WEBM) [Video (no audio)]",
    quality: "1080p HD",
    format: "WEBM",
    mediaType: "video",
    kind: "video",
    size: 0,
    codecs: "vp9"
  });
  equal(videoOnlyVm.iconKind, "video", "video-only iconKind");
  equal(videoOnlyVm.typeLabel, "Video Only", "video-only maps badge to Video Only");
  equal(videoOnlyVm.typeCls, "neutral", "video-only typeCls is neutral");
  equal(videoOnlyVm.sizeLabel, "\u2014", "unknown size uses em-dash");
  deepEqual(videoOnlyVm.specs, ["VP9"], "vp9 mapped to VP9");

  const nameOnlyAv = buildStreamViewModel({
    key: "name:794",
    name: "Clip MP4 file, 02:14, quality 794p HD [Video + Audio]",
    format: "MP4",
    mediaType: "both",
    kind: "video",
    size: 29.6 * 1024 * 1024
  });
  ok(nameOnlyAv.qualityLabel.includes("794p"), "name-only AV item keeps 794p in qualityLabel");
  equal(nameOnlyAv.qualityLabel, "794p HD", "name-only AV item derives 794p HD");

  const genericQualityOverride = buildStreamViewModel({
    key: "generic:794",
    quality: "Video",
    name: "Clip MP4 file, quality 794p HD [Video + Audio]",
    format: "MP4",
    mediaType: "both",
    kind: "video",
    size: 10 * 1024 * 1024
  });
  equal(genericQualityOverride.qualityLabel, "794p HD", "generic quality field falls back to name-parsed 794p HD");

  const nameOnlyAudio = buildStreamViewModel({
    key: "name:aud128",
    name: "Track - 128 kbps (M4A) [Audio only]",
    format: "M4A",
    mediaType: "audio",
    kind: "music",
    size: 3 * 1024 * 1024
  });
  equal(nameOnlyAudio.qualityLabel, "128 kbps", "name-only audio item derives 128 kbps");

  const genericAv = buildStreamViewModel({
    key: "generic:av",
    name: "Clip MP4 file [Video + Audio]",
    format: "MP4",
    mediaType: "both",
    kind: "video",
    size: 5 * 1024 * 1024
  });
  equal(genericAv.qualityLabel, "Video", "generic AV item without resolution maps to Video");

  const genericAudio = buildStreamViewModel({
    key: "generic:aud",
    name: "Track M4A file [Audio only]",
    format: "M4A",
    mediaType: "audio",
    kind: "music",
    size: 2 * 1024 * 1024
  });
  equal(genericAudio.qualityLabel, "Audio", "generic audio item without kbps maps to Audio");

  // deriveQuality direct checks: name-only, URL-dimension fallback, and negative guards
  equal(
    deriveQuality({
      name: "Clip MP4 file, 02:14, quality 794p HD [Video + Audio]",
      mediaType: "both",
      kind: "video"
    }),
    "794p HD",
    "deriveQuality resolves name-only AV item to 794p HD"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/v/720x1280/pl.mp4",
      mediaType: "both",
      kind: "video"
    }),
    "720p HD",
    "deriveQuality resolves URL dimension pair 720x1280 to 720p HD"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/v/640x360/pl.mp4",
      mediaType: "both",
      kind: "video"
    }),
    "360p",
    "deriveQuality resolves SD URL dimension pair without HD suffix"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/v/1080p/720x1280/pl.mp4"
    }),
    "720p HD",
    "deriveQuality prefers URL dimension pair over single-number rendition token"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/v/480p/pl.mp4"
    }),
    "480p",
    "deriveQuality resolves single-number rendition token 480p"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/v/clip_1080p60.mp4"
    }),
    "1080p",
    "deriveQuality resolves trailing fps rendition token 1080p60 to 1080p"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/12345678/pl.mp4"
    }),
    "Stream",
    "deriveQuality does not treat numeric path id as quality"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/video/12345.mp4"
    }),
    "Stream",
    "deriveQuality does not treat numeric filename id as quality"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/video/1080.mp4"
    }),
    "Stream",
    "deriveQuality requires rendition marker (p/x/quality) for single-number token"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/v/100x100/thumb.mp4"
    }),
    "Stream",
    "deriveQuality ignores tiny sub-144 dimension pairs"
  );
  equal(
    deriveQuality({
      url: "https://cdn.example.com/v/720x1280/audio.m4a",
      mediaType: "audio",
      kind: "music"
    }),
    "Audio",
    "deriveQuality does not apply video URL dimensions to audio items"
  );
}

// 5. groupStreamsForPanel
{
  const grouped = groupStreamsForPanel([
    {
      key: "platform:best",
      stream: "ytdl",
      quality: "Best",
      format: "MP4",
      mediaType: "both",
      kind: "video",
      name: "Clip - Best Quality (MP4) [Video + Audio]",
      downloadFileName: "Clip.mp4",
      size: 0
    },
    {
      key: "av:360",
      quality: "360p",
      format: "MP4",
      mediaType: "both",
      kind: "video",
      height: 360,
      name: "Clip - 360p (MP4) [Video + Audio]",
      downloadFileName: "Clip - 360p.mp4",
      size: 5 * 1024 * 1024
    },
    {
      key: "av:794-small",
      quality: "794p HD",
      format: "MP4",
      mediaType: "both",
      kind: "video",
      height: 794,
      name: "Clip - 794p HD (MP4) [Video + Audio]",
      downloadFileName: "Clip - 794p HD.mp4",
      size: 10 * 1024 * 1024
    },
    {
      key: "av:794-large",
      quality: "794p HD",
      format: "MP4",
      mediaType: "both",
      kind: "video",
      height: 794,
      name: "Clip - 794p HD (MP4) [Video + Audio]",
      downloadFileName: "Clip - 794p HD.mp4",
      size: 15 * 1024 * 1024
    },
    {
      key: "aud:64",
      quality: "64 kbps",
      format: "M4A",
      mediaType: "audio",
      kind: "music",
      name: "Clip - 64 kbps (M4A) [Audio only]",
      downloadFileName: "Clip.m4a",
      size: 1024 * 1024
    },
    {
      key: "aud:192",
      quality: "192 kbps",
      format: "M4A",
      mediaType: "audio",
      kind: "music",
      name: "Clip - 192 kbps (M4A) [Audio only]",
      downloadFileName: "Clip.m4a",
      size: 3 * 1024 * 1024
    },
    {
      key: "vid:1080",
      quality: "1080p HD",
      format: "WEBM",
      mediaType: "video",
      kind: "video",
      height: 1080,
      name: "Clip - 1080p HD (WEBM) [Video (no audio)]",
      downloadFileName: "Clip - 1080p HD (no audio).webm",
      size: 20 * 1024 * 1024
    },
    {
      key: "sub:en",
      quality: "English",
      format: "VTT",
      mediaType: "sub",
      kind: "sub",
      name: "Clip - English [VTT Subtitle]",
      downloadFileName: "Clip - English.vtt",
      size: 0
    },
    {
      key: "other:exe",
      quality: "",
      format: "EXE",
      kind: "file",
      mediaType: "file",
      url: "https://example.com/status.exe",
      name: "Clip EXE file [Program]",
      downloadFileName: "Clip.exe",
      size: 100
    }
  ]);

  equal(grouped.groups.length, 1, "Single group when all items share name Clip");
  const g = grouped.groups[0];
  deepEqual(
    g.sections.map((s) => s.id),
    ["av", "audio", "video", "subtitles", "other"],
    "Sections strictly in order av, audio, video, subtitles, other"
  );
  equal(g.sections[0].items.length, 2, "Synthetic Best dropped and duplicate 794p deduped");
  equal(g.sections[0].items[0].qualityLabel, "794p HD", "AV sorted height desc (794p first)");
  equal(g.sections[0].items[0].item.size, 15 * 1024 * 1024, "Dedupe kept larger 794p size");
  equal(g.sections[0].items[0].isBest, true, "Highest concrete AV row marked isBest");
  equal(g.sections[0].items[1].qualityLabel, "360p", "360p sorted second");
  equal(g.sections[0].items[1].isBest, false, "Lower AV row is not isBest");
  equal(g.sections[1].items[0].qualityLabel, "192 kbps", "Audio sorted kbps desc (192 first)");
  equal(g.sections[1].items[1].qualityLabel, "64 kbps", "Audio 64 kbps second");
  equal(g.sections[4].items[0].item.key, "other:exe", "EXE/status generic item lands in other section");

  // Multi-group split by targetVideo / name
  const vidA = { id: "a" };
  const vidB = { id: "b" };
  const multi = groupStreamsForPanel([
    { key: "a1", targetVideo: vidA, downloadFileName: "First.mp4", quality: "720p HD", format: "MP4", mediaType: "both", size: 1000 },
    { key: "b1", targetVideo: vidB, downloadFileName: "Second.mp4", quality: "480p", format: "MP4", mediaType: "both", size: 800 }
  ]);
  equal(multi.groups.length, 2, "Splits into 2 groups by targetVideo identity");
  equal(multi.groups[0].title, "First", "Group 0 title resolved");
  equal(multi.groups[1].title, "Second", "Group 1 title resolved");

  // Synthetic Best kept as sole AV row if no concrete AV exists
  const onlyBest = groupStreamsForPanel([
    {
      key: "platform:only",
      stream: "ytdl",
      quality: "Best",
      format: "MP4",
      mediaType: "both",
      name: "Solo - Best Quality (MP4) [Video + Audio]",
      downloadFileName: "Solo.mp4",
      size: 0
    }
  ]);
  equal(onlyBest.groups[0].sections[0].items.length, 1, "Keeps synthetic Best when no concrete AV row exists");
  equal(onlyBest.groups[0].sections[0].items[0].qualityLabel, "Best", "Sole synthetic row keeps Best label");
  equal(onlyBest.groups[0].sections[0].items[0].isBest, true, "Sole synthetic row gets isBest");

  // Sorting by name-parsed height and kbps when height/quality fields are absent
  const nameItems = [
    {
      key: "net:360",
      format: "MP4",
      mediaType: "both",
      kind: "video",
      name: "Clip MP4 file, quality 360p [Video + Audio]",
      downloadFileName: "Clip.mp4",
      size: 50 * 1024 * 1024
    },
    {
      key: "net:1080",
      format: "MP4",
      mediaType: "both",
      kind: "video",
      name: "Clip MP4 file, quality 1080p HD [Video + Audio]",
      downloadFileName: "Clip.mp4",
      size: 29.6 * 1024 * 1024
    },
    {
      key: "net:794",
      format: "MP4",
      mediaType: "both",
      kind: "video",
      name: "Clip MP4 file, quality 794p HD [Video + Audio]",
      downloadFileName: "Clip.mp4",
      size: 20 * 1024 * 1024
    },
    {
      key: "net:aud64",
      format: "M4A",
      mediaType: "audio",
      kind: "music",
      name: "Clip - 64 kbps (M4A) [Audio only]",
      downloadFileName: "Clip.m4a",
      size: 5 * 1024 * 1024
    },
    {
      key: "net:aud192",
      format: "M4A",
      mediaType: "audio",
      kind: "music",
      name: "Clip - 192 kbps (M4A) [Audio only]",
      downloadFileName: "Clip.m4a",
      size: 2 * 1024 * 1024
    }
  ];
  const nameGrouped = groupStreamsForPanel(nameItems);
  deepEqual(
    nameGrouped.groups[0].sections[0].items.map((v) => v.qualityLabel),
    ["1080p HD", "794p HD", "360p"],
    "AV sorted by name-parsed height desc even when smaller resolution has larger size"
  );
  equal(nameGrouped.groups[0].sections[0].items[0].isBest, true, "Highest name-parsed AV row marked isBest");
  deepEqual(
    nameGrouped.groups[0].sections[1].items.map((v) => v.qualityLabel),
    ["192 kbps", "64 kbps"],
    "Audio sorted by name-parsed kbps desc even when lower kbps has larger size"
  );
  equal(
    pillHintFromGroups(nameGrouped, nameItems),
    "1080p (29.6 MB)",
    "pillHintFromGroups derives 1080p (29.6 MB) from best view-model qualityLabel"
  );

  // pillHintFromGroups falls back to bestQuality(items) when best vm qualityLabel is generic
  const genericVmItem = {
    name: "Clip - 1080p HD [Video + Audio]",
    mediaType: "both",
    kind: "video",
    size: 29.6 * 1024 * 1024
  };
  equal(
    pillHintFromGroups(
      {
        groups: [
          {
            sections: [
              {
                items: [{ qualityLabel: "Video", isBest: true, estimated: false, item: genericVmItem }]
              }
            ]
          }
        ]
      },
      [genericVmItem]
    ),
    "1080p (29.6 MB)",
    "pillHintFromGroups falls back to bestQuality when vm qualityLabel is generic"
  );
}

// 6. Rendered DOM & interaction checks
{
  const fakeVideo = {
    duration: 134,
    videoHeight: 720,
    paused: false,
    currentTime: 5,
    src: "https://cdn.example.com/launch.mp4",
    currentSrc: "https://cdn.example.com/launch.mp4",
    closest: () => null,
    querySelector: () => null,
    querySelectorAll: () => [],
    getAttribute: () => "",
    getBoundingClientRect: () => ({ left: 10, top: 10, right: 650, bottom: 370, width: 640, height: 360 })
  };
  const renderEnv = makeDomEnv({
    href: "https://example.com/watch",
    hostname: "example.com",
    pathname: "/watch",
    docTitle: "Launch",
    videos: [fakeVideo]
  });
  renderEnv.mediaApi.setStreams([
    {
      url: "https://cdn.example.com/launch_720.mp4",
      kind: "video",
      mediaType: "both",
      size: 14.1 * 1024 * 1024
    },
    {
      url: "https://cdn.example.com/status.json",
      kind: "file",
      mediaType: "file",
      size: 256
    }
  ]);

  // Collapsed pill & chevron DOM/interaction checks before expandPanel()
  {
    const cShadow = renderEnv.mediaApi.host.shadowRoot;
    const cPill = cShadow.querySelector(".rea-pill");
    ok(cPill, "Collapsed pill rendered in shadow DOM");
    equal(cPill.classList.contains("is-expanded"), false, "Collapsed pill lacks is-expanded class");
    const cTrigger = cPill.querySelector(".rea-trigger");
    const cChevBtn = cPill.querySelector(".rea-chevbtn");
    const cDivider = cPill.querySelector(".rea-divider");
    ok(cChevBtn, "Chevron button (.rea-chevbtn) rendered inside pill");
    equal(cChevBtn.type, "button", "Chevron button has type=button");
    equal(cTrigger.querySelector(".rea-chev"), null, "Trigger no longer contains .rea-chev");
    ok(
      cPill.children.indexOf(cTrigger) >= 0 &&
      cPill.children.indexOf(cChevBtn) === cPill.children.indexOf(cTrigger) + 1 &&
      cPill.children.indexOf(cDivider) === cPill.children.indexOf(cChevBtn) + 1,
      "Chevron button sits between trigger and divider"
    );
    equal(cChevBtn.getAttribute("aria-expanded"), "false", "Collapsed chevBtn aria-expanded is false");
    equal(cChevBtn.title, "Show downloads", "Collapsed chevBtn title is Show downloads");
    equal(cChevBtn.getAttribute("aria-label"), "Show downloads", "Collapsed chevBtn aria-label is Show downloads");

    let chevStopProp = false;
    cPill.dispatchEvent({ type: "pointerdown", button: 0, target: cChevBtn, stopPropagation: () => { chevStopProp = true; } });
    equal(chevStopProp, false, "Pointerdown on chevBtn is excluded from pill drag");

    let trigStopProp = false;
    cPill.dispatchEvent({ type: "pointerdown", button: 0, target: cTrigger, stopPropagation: () => { trigStopProp = true; } });
    equal(trigStopProp, true, "Pointerdown on trigger initiates pill drag");

    // Clicking chevBtn expands, clicking again collapses (even with detail: 2)
    cChevBtn.click();
    const ePill = cShadow.querySelector(".rea-pill");
    const eChevBtn = cShadow.querySelector(".rea-chevbtn");
    ok(cShadow.querySelector(".rea-popover"), "Clicking chevBtn expands popover");
    equal(ePill.classList.contains("is-expanded"), true, "Expanded pill has is-expanded class");
    equal(eChevBtn.getAttribute("aria-expanded"), "true", "Expanded chevBtn aria-expanded is true");
    equal(eChevBtn.title, "Hide downloads", "Expanded chevBtn title is Hide downloads");
    equal(eChevBtn.getAttribute("aria-label"), "Hide downloads", "Expanded chevBtn aria-label is Hide downloads");

    eChevBtn.dispatchEvent({ type: "click", target: eChevBtn, detail: 2 });
    equal(cShadow.querySelector(".rea-popover"), null, "Clicking chevBtn (even detail: 2) toggles popover closed");
    equal(cShadow.querySelector(".rea-pill").classList.contains("is-expanded"), false, "Collapsed pill drops is-expanded class");
  }

  // Invalidated extension context: chevron & trigger still toggle locally without error toast; send paths still gate
  {
    const invEnv = makeDomEnv({
      href: "https://example.com/watch",
      hostname: "example.com",
      pathname: "/watch",
      docTitle: "Sample Page",
      videos: [fakeVideo]
    });
    invEnv.mediaApi.setHlsManifest(
      "https://cdn.example.com/master.m3u8",
      "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000000,RESOLUTION=1280x720,CODECS=\"avc1.64001f,mp4a.40.2\"\nhttps://cdn.example.com/720.m3u8\n"
    );
    invEnv.mediaApi.setStreams([
      {
        url: "https://cdn.example.com/master.m3u8",
        stream: "hls"
      }
    ]);
    invEnv.sandbox.chrome.runtime.id = undefined;
    invEnv.sandbox.chrome.runtime.sendMessage = () => {
      throw new Error("Extension context invalidated.");
    };

    const iShadow = invEnv.mediaApi.host.shadowRoot;
    iShadow.querySelector(".rea-chevbtn").click();
    ok(iShadow.querySelector(".rea-popover"), "Clicking chevBtn expands popover when extension context is invalidated");
    equal(iShadow.querySelector(".rea-toast"), null, "No error toast shown on chevBtn expand when context is invalidated");

    iShadow.querySelector(".rea-chevbtn").click();
    equal(iShadow.querySelector(".rea-popover"), null, "Clicking chevBtn collapses popover when extension context is invalidated");
    equal(iShadow.querySelector(".rea-toast"), null, "No error toast shown on chevBtn collapse when context is invalidated");

    iShadow.querySelector(".rea-trigger").click();
    ok(iShadow.querySelector(".rea-popover"), "Clicking trigger expands popover when extension context is invalidated");

    iShadow.querySelector(".rea-dlbtn").click();
    equal(invEnv.sentPayloads.length, 0, "Download button does not send when context is invalidated");
    ok(
      (iShadow.querySelector(".rea-toast")?.textContent || "").includes("refresh this page"),
      "Download button still surfaces reconnect toast when context is invalidated"
    );
  }

  renderEnv.mediaApi.expandPanel();
  const shadow = renderEnv.mediaApi.host.shadowRoot;
  const pill = shadow.querySelector(".rea-pill");
  ok(pill, "Pill rendered in shadow DOM");
  equal(pill.querySelector(".rea-helpbtn"), null, "helpButton removed from pill");
  equal(pill.querySelector(".rea-hint").textContent, "720p (14.1 MB)", "Pill hint shows quality + size");
  const subtitle = shadow.querySelector(".rea-subtitle");
  ok(subtitle && subtitle.textContent.includes("02:14") && subtitle.textContent.includes("1 streams"), "Header subtitle shows clock duration and playable stream count");
  const footHelp = shadow.querySelector(".rea-foothelp");
  ok(footHelp, "Help button moved to popover footer (.rea-foothelp)");
  const otherToggle = shadow.querySelector(".rea-other-toggle");
  ok(otherToggle && otherToggle.getAttribute("aria-expanded") === "false", "Other files toggle defaults collapsed");
  const otherBody = shadow.querySelector(".rea-other-body");
  ok(otherBody && otherBody.classList.contains("is-hidden"), "Other files body defaults hidden");
  otherToggle.click();
  equal(otherToggle.getAttribute("aria-expanded"), "true", "Clicking Other files toggle expands it");
  ok(!otherBody.classList.contains("is-hidden"), "Other files body visible after toggle");

  const dlBtn = shadow.querySelector(".rea-dlbtn");
  ok(dlBtn, "Download button present on concrete row");
  // Simulate Enter keydown bubbling from dlBtn to row: must not trigger row.click()
  const row = shadow.querySelector(".rea-row");
  row.dispatchEvent({ type: "keydown", key: "Enter", target: dlBtn });
  equal(renderEnv.sentPayloads.length, 0, "Enter on download button does not double-send via row keydown");

  dlBtn.click();
  equal(renderEnv.sentPayloads.length, 1, "Download button sends item immediately");
  ok(shadow.querySelector(".rea-popover"), "Popover stays open briefly for done feedback");
  ok(shadow.querySelector(".rea-dlbtn.is-done"), "Download button shows .is-done feedback state");
  const collapseTimers = renderEnv.scheduledTimeouts.filter((t) => t.ms === 700);
  ok(collapseTimers.length >= 1, "Schedules 700ms collapse timer");
  collapseTimers[collapseTimers.length - 1].fn();
  equal(shadow.querySelector(".rea-popover"), null, "Popover collapses after 700ms timer");

  // Re-expand and activate via row Enter key
  renderEnv.mediaApi.expandPanel();
  const row2 = shadow.querySelector(".rea-row");
  row2.dispatchEvent({ type: "keydown", key: "Enter", target: row2 });
  equal(renderEnv.sentPayloads.length, 2, "Row Enter key activates row download");
  equal(shadow.querySelector(".rea-popover"), null, "Row activation collapses popover immediately");

  // Estimated HLS size render check (setHlsManifest + setMeasuredSize -> ≈ marker -> ~ prefix)
  const hlsEnv = makeDomEnv({
    href: "https://example.com/watch",
    hostname: "example.com",
    pathname: "/watch",
    docTitle: "Movie",
    videos: [fakeVideo]
  });
  hlsEnv.mediaApi.setHlsManifest(
    "https://cdn.example.com/master.m3u8",
    "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000000,RESOLUTION=1280x720,CODECS=\"avc1.64001f,mp4a.40.2\"\nhttps://cdn.example.com/720.m3u8\n"
  );
  hlsEnv.mediaApi.setStreams([
    { url: "https://cdn.example.com/master.m3u8", stream: "hls" }
  ]);
  hlsEnv.mediaApi.setMeasuredSize("https://cdn.example.com/720.m3u8", "", "", 14.1 * 1024 * 1024, "mp4");
  hlsEnv.mediaApi.expandPanel();
  const hlsShadow = hlsEnv.mediaApi.host.shadowRoot;
  ok(hlsShadow.querySelector(".rea-hint").textContent.includes("~14.1 MB"), "Pill hint prefixes ~ for estimated HLS size");
  equal(hlsShadow.querySelector(".rea-size").textContent, "~14.1 MB", "Row size prefixes ~ for estimated HLS size");

  // DRM row check on Netflix permalink
  const drmEnv = makeDomEnv({
    href: "https://www.netflix.com/watch/80057281",
    hostname: "www.netflix.com",
    pathname: "/watch/80057281",
    docTitle: "Show - Netflix",
    videos: [fakeVideo]
  });
  drmEnv.mediaApi.expandPanel();
  const drmShadow = drmEnv.mediaApi.host.shadowRoot;
  const drmRow = drmShadow.querySelector(".rea-row.is-disabled");
  ok(drmRow, "DRM row renders with is-disabled class");
  equal(drmRow.tabIndex, -1, "DRM row is not keyboard focusable");
  equal(drmRow.querySelector(".rea-dlbtn"), null, "DRM row omits download action button");

  // Live-harness regression: zero videoHeight + URL dimension + audio kbps from raw.name
  const zeroHeightVideo = {
    duration: 90,
    videoHeight: 0,
    paused: false,
    currentTime: 2,
    src: "https://cdn.example.com/v/720x1280/pl.mp4",
    currentSrc: "https://cdn.example.com/v/720x1280/pl.mp4",
    closest: () => null,
    querySelector: () => null,
    querySelectorAll: () => [],
    getAttribute: () => "",
    getBoundingClientRect: () => ({ left: 10, top: 10, right: 650, bottom: 370, width: 640, height: 360 })
  };
  const liveRegEnv = makeDomEnv({
    href: "https://example.com/watch",
    hostname: "example.com",
    pathname: "/watch",
    docTitle: "Live Clip",
    videos: [zeroHeightVideo]
  });
  liveRegEnv.mediaApi.setStreams([
    {
      url: "https://cdn.example.com/v/720x1280/pl.mp4",
      kind: "video",
      mediaType: "both",
      size: 29.6 * 1024 * 1024
    },
    {
      url: "https://cdn.example.com/track.m4a",
      kind: "music",
      mediaType: "audio",
      name: "Live Clip - 128 kbps",
      size: 3 * 1024 * 1024
    }
  ]);
  liveRegEnv.mediaApi.expandPanel();
  const liveShadow = liveRegEnv.mediaApi.host.shadowRoot;
  equal(liveShadow.querySelector(".rea-hint").textContent, "720p (29.6 MB)", "Zero-height URL-dimension video yields 720p pill hint instead of Stream");
  const liveQuals = liveShadow.querySelectorAll(".rea-qtext").map((el) => el.textContent);
  deepEqual(liveQuals, ["720p HD", "128 kbps"], "Zero-height URL-dimension video and kbps audio render concrete labels");
}

// 7. Source contracts
ok(
  mediaSource.includes("max-height: min(320px, calc(100vh - 24px))"),
  "Popover CSS enforces max-height min(320px, calc(100vh - 24px))"
);
ok(
  mediaSource.includes("blur(12px)"),
  "Popover CSS uses blur(12px)"
);
ok(
  !mediaSource.includes(".rea-num"),
  ".rea-num is completely absent from media.js"
);
ok(
  mediaSource.includes("rea-foothelp"),
  "rea-foothelp exists in media.js"
);
ok(
  !mediaSource.includes("pill.append(trigger, divider, helpButton"),
  "Pill markup no longer appends helpButton to pill"
);
ok(
  /const qualityDetail = isAudio[\s\S]{0,120}quality \$\{qualityLabel\}[\s\S]{0,160}name = `\$\{itemTitle\} \$\{formatExt\} file \$\{typeTag\}\$\{details \? ", " \+ details : ""\}`/.test(mediaSource),
  "collect() non-YouTube network branch embeds qualityLabel into rebuilt name"
);
ok(
  /height:\s*mediaType === "both" \? \(reportedHeight \|\| 0\) : 0/.test(mediaSource),
  "collect() non-YouTube network branch sets height on found item"
);
ok(
  /const chevBtn = document\.createElement\("button"\);[\s\S]{0,200}chevBtn\.className = "rea-chevbtn"/.test(mediaSource),
  "rea-chevbtn button is created in render"
);
ok(
  mediaSource.includes("hint.append(hintText);") && !/hint\.append\([^)]*chevron/.test(mediaSource),
  "hint.append only includes hintText and does not append chevron"
);
ok(
  mediaSource.includes('attachPanelDrag(pill, ".rea-dismiss, .rea-chevbtn")'),
  "attachPanelDrag pill exclusion string includes .rea-chevbtn"
);
ok(
  /function togglePanelExpanded\(\)/.test(mediaSource) &&
  /trigger\.addEventListener\("click"[\s\S]{0,400}togglePanelExpanded\(\)/.test(mediaSource) &&
  /chevBtn\.addEventListener\("click"[\s\S]{0,120}togglePanelExpanded\(\)/.test(mediaSource),
  "togglePanelExpanded function exists and both trigger and chevBtn handlers reference it"
);
ok(
  /\.rea-pill\.is-expanded \.rea-chev\s*\{\s*transform:\s*rotate\(180deg\);\s*\}/.test(mediaSource),
  ".rea-pill.is-expanded .rea-chev rotation CSS is present"
);
ok(
  mediaSource.includes('chevBtn.setAttribute("aria-expanded", expanded ? "true" : "false")'),
  "aria-expanded is set on chevBtn in render"
);
ok(
  /@media \(prefers-reduced-motion: reduce\)[\s\S]{0,200}\.rea-chevbtn,\s*\.rea-chev/.test(mediaSource),
  "prefers-reduced-motion transition:none selector includes .rea-chevbtn and .rea-chev"
);
{
  const toggleFnMatch = mediaSource.match(/function togglePanelExpanded\(\) \{[\s\S]*?\n    \}/);
  ok(
    Boolean(toggleFnMatch) && !toggleFnMatch[0].includes("isContextInvalidated"),
    "togglePanelExpanded body does not call isContextInvalidated"
  );
  ok(
    /dlBtn\.addEventListener\("click"[\s\S]{0,1200}isContextInvalidated\(\)/.test(mediaSource),
    "dlBtn click handler retains isContextInvalidated gate"
  );
  ok(
    /row\.addEventListener\("click"[\s\S]{0,400}sendItems\(\[item\]\)/.test(mediaSource) &&
    /function sendItems\(items\)\s*\{[\s\S]{0,200}isContextInvalidated\(\)/.test(mediaSource),
    "row click handler routes through sendItems with isContextInvalidated gate"
  );
}

console.log(`media-overlay: ${checks} checks passed`);
