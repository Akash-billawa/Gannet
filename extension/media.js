// Gannet media panel: detects playable media on the page (video/audio elements,
// <source> children, Open Graph / Twitter stream metadata, and direct media
// links), merges HLS/DASH manifests observed by the worker's webRequest tap
// (MSE pages expose no URL in the DOM), renders an IDM-parity draggable floating
// panel and dropdown menu, and hands the operator's confirmed choices to the
// Gannet native host. Manifest entries are sent as stream items; progressive
// http(s) files stay direct.
(() => {
  "use strict";
  if (window.__gannetMediaInstalled) return;
  window.__gannetMediaInstalled = true;

  // Boundary-aware host matching: "www.youtube.com" and "youtube.com" match,
  // but "evilyoutube.com" and "youtube.com.evil.com" do not. Substring checks
  // on a hostname/URL (CodeQL js/incomplete-url-substring-sanitization) accept
  // both attack shapes, so every site check below goes through hostMatches().
  function hostMatches(host, domain) {
    const h = String(host || "").trim().toLowerCase().replace(/\.$/, "");
    const d = String(domain || "").trim().toLowerCase();
    return !!h && !!d && (h === d || h.endsWith("." + d));
  }

  function hostnameOfUrl(raw) {
    const value = String(raw || "").trim();
    if (!value) return "";
    try {
      const u = new URL(value);
      if (u.protocol === "blob:" || u.protocol === "filesystem:") {
        try { return new URL(u.pathname).hostname.toLowerCase(); } catch (_) { return ""; }
      }
      return (u.hostname || "").toLowerCase();
    } catch (_) { return ""; }
  }

  function urlHostMatches(raw, domain) {
    return hostMatches(hostnameOfUrl(raw), domain);
  }

  // "<name>.<tld>" / "<name>.<sld>.<tld>" hosts such as google.com,
  // google.co.uk, www.google.de, yandex.ru - with an optional single
  // subdomain label in front (www., m., mail., ...).
  function hostMatchesAnyTld(host, name) {
    const h = String(host || "").trim().toLowerCase().replace(/\.+$/g, "");
    if (!h) return false;
    const labels = h.split(".");
    const at = labels.indexOf(String(name || "").toLowerCase());
    if (at < 0 || at > 1) return false;
    const rest = labels.slice(at + 1);
    return rest.length >= 1 && rest.length <= 2 && rest.every((l) => /^[a-z]{2,3}$/.test(l));
  }

  const isWhatsAppPage = (() => {
    try {
      const loc = typeof location !== "undefined" ? location : (typeof window !== "undefined" ? window.location : null);
      if (!loc) return false;
      const h = loc.hostname || (loc.href ? new URL(loc.href).hostname : "") || "";
      return hostMatches(h, "whatsapp.com") || hostMatches(h, "whatsapp.net");
    } catch (_) {
      return false;
    }
  })();
  if (isWhatsAppPage) return;

  const VIDEO_EXT = new Set(["mp4", "webm", "mkv", "mov", "m4v", "avi", "flv", "wmv", "mpg", "mpeg", "ts", "ogv"]);
  const AUDIO_EXT = new Set(["mp3", "m4a", "aac", "ogg", "oga", "opus", "wav", "flac", "wma", "mid", "midi"]);
  const SUB_EXT = new Set(["srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc"]);
  const DOC_EXT = new Set(["pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "rtf", "odt", "csv"]);
  const ARCHIVE_EXT = new Set(["zip", "rar", "7z", "tar", "gz", "bz2", "xz", "iso"]);
  const PROGRAM_EXT = new Set(["exe", "msi", "apk", "dmg"]);
  const SKIP_EXT = new Set(["m3u8", "mpd"]);
  const MEDIA_META = [
    "og:video", "og:video:url", "og:video:secure_url",
    "og:audio", "og:audio:url", "og:audio:secure_url",
    "twitter:player:stream"
  ];

  function parseTelegramStreamInfo(url) {
    try {
      const u = new URL(url, location.href);
      if (!/(?:^|\.)telegram\.org$/i.test(u.hostname)) return null;
      if (!/\/(?:[a-z]+\/)?(?:stream|d|download|progressive)\//i.test(u.pathname)) return null;
      const seg = u.pathname.split("/").filter(Boolean).pop() || "";
      let decoded = seg;
      try { decoded = decodeURIComponent(seg); } catch (_) {}
      if (decoded.startsWith("{") && decoded.endsWith("}")) {
        const json = JSON.parse(decoded);
        if (json && typeof json === "object") {
          const fileName = typeof json.fileName === "string" ? json.fileName.trim() : "";
          const mimeType = typeof json.mimeType === "string" ? json.mimeType.split(";")[0].trim().toLowerCase() : "";
          const size = Number(json.size) > 0 ? Number(json.size) : 0;
          return { fileName, mimeType, size };
        }
      }
    } catch (_) {}
    return null;
  }

  function mimeToExt(mime) {
    const m = String(mime || "").split(";")[0].trim().toLowerCase();
    const map = {
      "video/mp4": "mp4",
      "video/webm": "webm",
      "video/x-matroska": "mkv",
      "video/quicktime": "mov",
      "video/x-m4v": "m4v",
      "video/ogg": "ogv",
      "audio/mpeg": "mp3",
      "audio/mp4": "m4a",
      "audio/ogg": "ogg",
      "audio/opus": "opus",
      "audio/aac": "aac",
      "audio/wav": "wav",
      "audio/flac": "flac",
      "application/pdf": "pdf",
      "application/zip": "zip"
    };
    return map[m] || "";
  }

  function isTelegramSwUrl(url) {
    try {
      if (!url || !/^https?:/i.test(url)) return false;
      const u = new URL(url, location.href);
      if (!/(?:^|\.)(?:telegram\.org|telesco\.pe)$/i.test(u.hostname)) return false;
      if (/\/(?:[a-z]+\/)?(?:d|download)\/[^/?#]+/i.test(u.pathname)) return true;
      if (/(?:^|\.)(?:web[akz]?\.telegram\.org|telegram\.org)$/i.test(u.hostname)
        && /\/(?:[a-z]+\/)?(?:stream|progressive)\/[^/?#]+/i.test(u.pathname)) {
        return true;
      }
      return false;
    } catch (_) {
      return false;
    }
  }

  function extOf(url) {
    try {
      const tgInfo = parseTelegramStreamInfo(url);
      if (tgInfo) {
        if (tgInfo.fileName) {
          const dot = tgInfo.fileName.lastIndexOf(".");
          if (dot >= 0) {
            const candidate = tgInfo.fileName.slice(dot + 1).toLowerCase();
            if (/^[a-z0-9]{1,10}$/.test(candidate)) return candidate;
          }
        }
        const fromMime = mimeToExt(tgInfo.mimeType);
        if (fromMime) return fromMime;
        return "";
      }
      const path = new URL(url, location.href).pathname;
      const base = path.slice(path.lastIndexOf("/") + 1);
      const dot = base.lastIndexOf(".");
      if (dot < 0) return "";
      const ext = base.slice(dot + 1).toLowerCase();
      return /^[a-z0-9]{1,10}$/.test(ext) ? ext : "";
    } catch (_) {
      return "";
    }
  }

  function kindOf(url, hint) {
    const ext = extOf(url);
    if (VIDEO_EXT.has(ext)) return "video";
    if (AUDIO_EXT.has(ext)) return "music";
    if (SUB_EXT.has(ext)) return "sub";
    if (DOC_EXT.has(ext)) return "doc";
    if (ARCHIVE_EXT.has(ext)) return "archive";
    if (PROGRAM_EXT.has(ext)) return "file";
    if (hint === "audio") return "music";
    if (hint === "video") return "video";
    if (hint === "sub") return "sub";
    if (hint === "doc") return "doc";
    return "";
  }

  function isMediaFragment(url) {
    if (!url) return false;
    const probe = String(url).toLowerCase();
    if (/\.(ts|m4s|m4v-frag|mp4-frag)(?:$|[?#/&=])/i.test(probe)) return true;
    if (/[\b_/](seg|segment|chunk|frag|sq)[-_0-9]+/i.test(probe)) return true;
    if (probe.includes("/range/") || probe.includes("&range=") || probe.includes("?range=")) return true;
    if (probe.includes("/vid/avc1/") || probe.includes("/vid/audio/")) return true;
    if (/\/(init|chunk)[-_0-9]*\.(mp4|m4s)/i.test(probe)) return true;
    return false;
  }

  function decodeHtmlEntities(str) {
    if (!str || typeof str !== "string" || !str.includes("&")) return str || "";
    const named = { "&amp;": "&", "&quot;": '"', "&apos;": "'", "&lt;": "<", "&gt;": ">", "&nbsp;": " " };
    // Single pass: replacement text is never rescanned, so "&amp;lt;" decodes
    // to "&lt;" (not "<") and "&#38;#60;" to "&#60;". Decoding &amp; first in a
    // replace chain unescaped twice (CodeQL js/double-escaping).
    return str.replace(/&amp;|&quot;|&apos;|&lt;|&gt;|&nbsp;|&#(\d+);|&#x([0-9a-f]+);/gi, (match, dec, hex) => {
      if (dec !== undefined) return String.fromCharCode(parseInt(dec, 10));
      if (hex !== undefined) return String.fromCharCode(parseInt(hex, 16));
      const key = match.toLowerCase();
      return Object.prototype.hasOwnProperty.call(named, key) ? named[key] : match;
    });
  }

  function cleanTitle(raw) {
    let t = decodeHtmlEntities(raw || document.title || "video").trim();
    // Strip leading notification counters like "(140) ", "(1) ", "(99+) "
    t = t.replace(/^\([0-9+]+\)\s*/, "").trim();
    // Strip site branding suffixes
    t = t.replace(/\s*[-–|•:\/]\s*(YouTube(?:\s*Music)?|Netflix|Disney\+?\s*(?:Hotstar)?|Hotstar|Amazon(?:\s*Prime\s*Video)?|Prime\s*Video|Twitter|X|Reddit|TikTok|Instagram|Threads|Facebook|Twitch|Vimeo|Dailymotion|Bilibili|Crunchyroll|Hulu|HBO(?:\s*Max)?|Max|SoundCloud|Spotify|Coursera|Udemy|Khan\s*Academy|Internet\s*Archive|Watch\s*Free\s*Online|Watch\s*Online|Watch\s*HD|Free\s*Movies?|Stream(?:ing)?|Google(?:\s*Search)?|Bing(?:\s*Search)?|Yahoo(?:\s*Search)?|DuckDuckGo|Baidu).*$/i, "").trim();
    // Strip trailing media container extensions from titles (e.g. "Movie.mp4" -> "Movie")
    t = t.replace(/\.(mp4|webm|mkv|mov|m4v|avi|flv|wmv|ts|mp3|m4a|aac|opus|ogg|wav|flac)$/i, "").trim();
    // Strip trailing " / X" e.g. "Home / X" or "Profile / X"
    t = t.replace(/\s*[\/|\-]\s*X$/i, "").trim();
    t = t.replace(/\s+/g, " ");
    // Expand truncation limit from 65 to 140 chars, breaking cleanly on word boundary if possible
    if (t.length > 140) {
      const truncated = t.slice(0, 140);
      const lastSpace = truncated.lastIndexOf(" ");
      t = (lastSpace > 80 ? truncated.slice(0, lastSpace) : truncated).trim();
    }
    return t || "video";
  }

  function getYouTubeVideoId() {
    try {
      const path = location.pathname;
      if (path.startsWith("/shorts/")) {
        return path.split("/shorts/")[1].split(/[?#&/]/)[0];
      }
      if (path.startsWith("/watch")) {
        return new URLSearchParams(location.search).get("v") || "";
      }
      if (path.startsWith("/live/")) {
        return path.split("/live/")[1].split(/[?#&/]/)[0];
      }
    } catch (_) {}
    return "";
  }

  function getYouTubeTitle() {
    try {
      // 1. YouTube Shorts active reel title
      const activeReel = document.querySelector("ytd-reel-video-renderer[is-active], ytd-reel-video-renderer.active, [is-active]");
      if (activeReel) {
        const el = activeReel.querySelector("h2.title, yt-formatted-string.title, [id='title'], h2, .ytd-reel-player-header-renderer .title, .reel-player-header-renderer .title");
        if (el && el.innerText && el.innerText.trim()) {
          return cleanTitle(el.innerText.trim());
        }
      }

      // 2. Regular watch page title in DOM
      const watchTitle = document.querySelector("ytd-watch-metadata #title h1, h1.ytd-watch-metadata, #above-the-fold #title");
      if (watchTitle && watchTitle.innerText && watchTitle.innerText.trim()) {
        return cleanTitle(watchTitle.innerText.trim());
      }

      // 3. Document title (cleaned)
      if (document.title) {
        return cleanTitle(document.title);
      }
    } catch (_) {}
    return "video";
  }

  let episodeLabelCache = { href: "", label: "", at: 0 };
  const EPISODE_RETRY_MS = 5000;

  function getElementRect(el) {
    if (!el || typeof el.getBoundingClientRect !== "function") return null;
    const r = el.getBoundingClientRect();
    if (!r || !Number.isFinite(r.left) || !Number.isFinite(r.top) || !Number.isFinite(r.right) || !Number.isFinite(r.bottom)) {
      return null;
    }
    return r;
  }

  function hasPositiveArea(r) {
    return Boolean(r && r.right > r.left && r.bottom > r.top);
  }

  function rectsOverlap(a, b) {
    return a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top;
  }

  function extractEpisodeLabel(videoEl) {
    const href = (typeof location !== "undefined" && location && location.href) ? location.href : "";
    const now = Date.now();
    if (episodeLabelCache.href === href) {
      if (episodeLabelCache.label) return episodeLabelCache.label;
      if (now - episodeLabelCache.at < EPISODE_RETRY_MS) return "";
    }
    let bestLabel = "";
    let bestRawLen = Infinity;
    try {
      const targetVideo = videoEl || pickActiveVideo() || document.querySelector("video");
      const videoRect = getElementRect(targetVideo);
      const nodes = document.querySelectorAll("p, span, div, h1, h2, h3, h4, li, a");
      for (const el of nodes) {
        if (!el) continue;
        const rawText = String(el.textContent || "").replace(/\s+/g, " ").trim();
        if (!rawText || rawText.length > 200) continue;
        const m = rawText.match(/^S(\d{1,2})\s+E(\d{1,3})\s+(.+)$/i);
        if (!m) continue;
        if (hasPositiveArea(videoRect)) {
          const elRect = getElementRect(el);
          if (elRect && !rectsOverlap(elRect, videoRect)) continue;
        }
        let name = m[3].split(/[\u00B7|]/)[0];
        name = name.replace(/(?:\s*[-–—•]\s*|\s+)(?:\d+\s*h(?:\s*\d+\s*m(?:in)?)?|\d+\s*m(?:in)?)\s*$/i, "");
        name = name.replace(/\s+/g, " ").trim();
        if (!name) continue;
        if (name.length > 80) name = name.slice(0, 80).trim();
        if (!name) continue;
        if (rawText.length < bestRawLen) {
          bestRawLen = rawText.length;
          const season = parseInt(m[1], 10);
          const episode = parseInt(m[2], 10);
          bestLabel = `S${season} E${episode} ${name}`;
        }
      }
    } catch (_) {}
    episodeLabelCache = { href, label: bestLabel, at: now };
    return bestLabel;
  }

  function appendEpisodeLabel(title, videoEl) {
    const base = String(title || "").trim();
    const label = extractEpisodeLabel(videoEl);
    if (!label) return base;
    if (base && base.toLowerCase().includes(label.toLowerCase())) return base;
    return base ? `${base} - ${label}` : label;
  }

  function getMediaTitle(videoEl) {
    return appendEpisodeLabel(getBaseMediaTitle(videoEl), videoEl);
  }

  function getBaseMediaTitle(videoEl) {
    try {
      const host = location.hostname.toLowerCase();

      // YouTube / YouTube Shorts / YouTube Music
      if (hostMatches(host, "youtube.com") || host === "youtu.be") {
        if (hostMatches(host, "music.youtube.com")) {
          const song = document.querySelector("ytmusic-player-bar .title")?.innerText?.trim();
          const artist = document.querySelector("ytmusic-player-bar .byline")?.innerText?.trim();
          if (song && artist) return cleanTitle(`${artist} - ${song}`);
          if (song) return cleanTitle(song);
        }
        return getYouTubeTitle();
      }

      // Netflix: extract both show and episode info or title page metadata
      if (hostMatches(host, "netflix.com")) {
        const titleContainer = document.querySelector(".video-title, [data-uia='video-title']");
        if (titleContainer) {
          const show = titleContainer.querySelector("h4")?.innerText?.trim();
          const ep = titleContainer.querySelector("span, .ellipsize-text")?.innerText?.trim();
          if (show && ep) return cleanTitle(`${show} - ${ep}`);
          if (show) return cleanTitle(show);
          if (ep) return cleanTitle(ep);
        }
        const netflixTitleEl = document.querySelector(".video-title h4, .ellipsize-text, [data-uia='video-title'], .title-title, [data-uia='title-info-title']");
        if (netflixTitleEl && netflixTitleEl.innerText && netflixTitleEl.innerText.trim()) {
          return cleanTitle(netflixTitleEl.innerText.trim());
        }
      }

      // Twitter / X: extract tweet text and author
      if (hostMatches(host, "twitter.com") || hostMatches(host, "x.com")) {
        let article = videoEl ? videoEl.closest("article") : null;
        if (!article) {
          const videos = Array.from(document.querySelectorAll("article video"));
          const activeVideo = videos.find((v) => !v.paused) || videos[0];
          if (activeVideo) article = activeVideo.closest("article");
        }
        if (!article) article = document.querySelector('article[data-testid="tweet"]');
        if (article) {
          const textEl = article.querySelector('[data-testid="tweetText"]');
          const userEl = article.querySelector('[data-testid="User-Name"]');
          let author = "";
          if (userEl) {
            const authorText = userEl.innerText.split("\n")[0].trim();
            if (authorText) author = authorText;
          }
          if (textEl && textEl.innerText.trim()) {
            const text = textEl.innerText.trim().replace(/https?:\/\/t\.co\/\S+/g, "").replace(/\s+/g, " ").trim();
            if (text) return cleanTitle(author ? `${author} - ${text}` : text);
          }
          if (author) return cleanTitle(`${author} Tweet Video`);
        }
      }

      // Twitch: channel name + stream title
      if (hostMatches(host, "twitch.tv")) {
        const streamTitle = document.querySelector("[data-a-target='stream-title'], h2[data-a-target='stream-title']")?.innerText?.trim();
        const channelName = document.querySelector("h1[data-a-target='channel-header-title'], a[data-a-target='user-channel-link']")?.innerText?.trim();
        if (channelName && streamTitle) return cleanTitle(`${channelName} - ${streamTitle}`);
        if (streamTitle) return cleanTitle(streamTitle);
        if (channelName) return cleanTitle(`${channelName} Stream`);
      }

      // Reddit: extract post title
      if (hostMatches(host, "reddit.com")) {
        const post = videoEl ? (videoEl.closest("shreddit-post") || videoEl.closest('[data-testid="post-container"]')) : null;
        if (post) {
          const postTitle = post.getAttribute("post-title") || post.querySelector("h1, h2, [slot='title']")?.innerText;
          if (postTitle && postTitle.trim()) return cleanTitle(postTitle.trim());
        }
      }

      // TikTok: extract caption
      if (hostMatches(host, "tiktok.com")) {
        const desc = document.querySelector('[data-e2e="browse-video-desc"], [data-e2e="video-desc"]');
        if (desc && desc.innerText.trim()) return cleanTitle(desc.innerText.trim());
      }

      // Instagram / Threads: extract caption
      if (hostMatches(host, "instagram.com") || hostMatches(host, "threads.net")) {
        const caption = document.querySelector("article h1, h1")?.innerText?.trim();
        if (caption && caption.length > 3) return cleanTitle(caption);
      }

      // Bilibili
      if (hostMatches(host, "bilibili.com")) {
        const bTitle = document.querySelector("h1.video-title, h1.bpx-player-video-info-title, [data-title]")?.innerText?.trim();
        if (bTitle) return cleanTitle(bTitle);
      }

      // Vimeo
      if (hostMatches(host, "vimeo.com")) {
        const vTitle = document.querySelector(".vp-title-header h1, h1.vp-video-header-title, h1")?.innerText?.trim();
        if (vTitle) return cleanTitle(vTitle);
      }

      // OpenGraph / Twitter card metadata
      const ogTitle = document.querySelector('meta[property="og:title"]')?.getAttribute("content");
      if (ogTitle && ogTitle.trim() && !/^(x|twitter|home)$/i.test(ogTitle.trim())) {
        return cleanTitle(ogTitle);
      }
      const twTitle = document.querySelector('meta[name="twitter:title"]')?.getAttribute("content");
      if (twTitle && twTitle.trim() && !/^(x|twitter|home)$/i.test(twTitle.trim())) {
        return cleanTitle(twTitle);
      }

      // Main h1
      const h1 = document.querySelector("h1");
      if (h1 && h1.innerText.trim() && h1.innerText.trim().length > 3 && h1.innerText.trim().length < 120) {
        return cleanTitle(h1.innerText.trim());
      }

      // Inspect video element attributes or filename if document title is generic
      if (videoEl) {
        const vTitle = videoEl.getAttribute("title") || videoEl.getAttribute("aria-label");
        if (vTitle && vTitle.trim()) return cleanTitle(vTitle.trim());
        const vSrc = videoEl.currentSrc || videoEl.src || videoEl.querySelector("source")?.getAttribute("src");
        if (vSrc && !vSrc.startsWith("blob:") && !vSrc.startsWith("data:")) {
          const tgInfo = parseTelegramStreamInfo(vSrc);
          if (tgInfo && tgInfo.fileName) {
            const stem = tgInfo.fileName.replace(/\.[a-zA-Z0-9]{1,10}$/, "").trim();
            if (stem) return cleanTitle(stem);
          }
          try {
            const rawFileName = decodeURIComponent(new URL(vSrc, location.href).pathname.split("/").pop() || "");
            const baseName = rawFileName.replace(/\.[a-zA-Z0-9]{2,8}$/, "").replace(/[_\-]+/g, " ").trim();
            if (baseName && baseName.length > 3 && !/^(video|media|play|stream|chunk|seg)/i.test(baseName)) {
              const docTitle = (document.title || "").toLowerCase();
              if (/^(video player|player|watch|home|dashboard|media|index)$/i.test(docTitle) || !docTitle) {
                return cleanTitle(baseName);
              }
            }
          } catch (_) {}
        }
      }
    } catch (_) {}

    return cleanTitle(document.title);
  }

  function isPlatformPermalink() {
    try {
      const host = location.hostname.toLowerCase();
      const path = location.pathname.toLowerCase();
      if (hostMatches(host, "youtube.com") || host === "youtu.be") {
        return path.startsWith("/watch") || path.startsWith("/shorts") || path.startsWith("/live");
      }
      if (hostMatches(host, "hotstar.com") || hostMatches(host, "netflix.com") || hostMatches(host, "twitch.tv")) {
        return true;
      }
      if (hostMatches(host, "twitter.com") || hostMatches(host, "x.com")) {
        return path.includes("/status/");
      }
      if (hostMatches(host, "reddit.com") || host === "v.redd.it") {
        return path.includes("/comments/");
      }
      if (hostMatches(host, "tiktok.com")) {
        return path.includes("/video/");
      }
      if (hostMatches(host, "vimeo.com")) {
        return /\/[0-9]+/.test(path);
      }
      if (hostMatches(host, "dailymotion.com")) {
        return path.includes("/video/");
      }
      if (hostMatches(host, "bilibili.com")) {
        return /^(?:\/[a-z]{2})?\/(?:video\/|bangumi\/play\/|medialist\/)/.test(path);
      }
      if (hostMatches(host, "bilibili.tv")) {
        return path.includes("/video/") || path.includes("/bangumi/");
      }
    } catch (_) {}
    return false;
  }

  function isSearchEngine() {
    try {
      const host = location.hostname.toLowerCase();
      const path = location.pathname.toLowerCase();
      if (hostMatches(host, "bing.com")) return true;
      if (hostMatchesAnyTld(host, "google") && (path.startsWith("/search") || path === "/" || path.startsWith("/webhp"))) return true;
      if (hostMatchesAnyTld(host, "yahoo") && path.includes("search")) return true;
      if (hostMatches(host, "duckduckgo.com")) return true;
      if (hostMatches(host, "baidu.com") && path.includes("s")) return true;
      if (hostMatchesAnyTld(host, "yandex") && path.includes("search")) return true;
    } catch (_) {}
    return false;
  }

  const DEEP_ROOTS_TTL_MS = 1500;
  const DEEP_ROOTS_MAX_ROOTS = 64;
  const DEEP_ROOTS_MAX_ELEMENTS = 2500;
  let deepRootsCache = null;

  const isTopFrame = (() => {
    try {
      return window.top === window;
    } catch (_) {
      return false;
    }
  })();

  function safeNumber(value) {
    const n = Number(value);
    return Number.isFinite(n) ? n : 0;
  }

  function collectDeepRoots() {
    const now = Date.now();
    if (deepRootsCache && now - deepRootsCache.at < DEEP_ROOTS_TTL_MS) {
      return deepRootsCache;
    }
    const roots = [document];
    const seenRoots = new Set([document]);
    const offsets = new Map();
    offsets.set(document, { dx: 0, dy: 0 });
    const queue = [{ root: document, dx: 0, dy: 0 }];
    let visitedElements = 0;

    while (queue.length && roots.length < DEEP_ROOTS_MAX_ROOTS && visitedElements < DEEP_ROOTS_MAX_ELEMENTS) {
      const current = queue.shift();
      const scope = current.root;
      if (!scope || typeof scope.querySelectorAll !== "function") continue;
      let elements;
      try {
        elements = scope.querySelectorAll("*");
      } catch (_) {
        elements = null;
      }
      if (!elements || !elements.length) continue;

      for (let i = 0; i < elements.length && visitedElements < DEEP_ROOTS_MAX_ELEMENTS; i++) {
        visitedElements++;
        const el = elements[i];
        if (!el) continue;

        try {
          const sr = el.shadowRoot;
          if (sr && !seenRoots.has(sr) && roots.length < DEEP_ROOTS_MAX_ROOTS) {
            seenRoots.add(sr);
            roots.push(sr);
            offsets.set(sr, { dx: current.dx, dy: current.dy });
            queue.push({ root: sr, dx: current.dx, dy: current.dy });
          }
        } catch (_) {}

        try {
          const tag = typeof el.tagName === "string" ? el.tagName.toUpperCase() : "";
          if (tag === "IFRAME" || tag === "FRAME") {
            const frameDoc = el.contentDocument;
            if (frameDoc && !seenRoots.has(frameDoc) && roots.length < DEEP_ROOTS_MAX_ROOTS) {
              let fx = 0;
              let fy = 0;
              try {
                if (typeof el.getBoundingClientRect === "function") {
                  const r = el.getBoundingClientRect();
                  if (r) {
                    fx = safeNumber(r.left);
                    fy = safeNumber(r.top);
                  }
                }
              } catch (_) {}
              const dx = current.dx + fx;
              const dy = current.dy + fy;
              seenRoots.add(frameDoc);
              roots.push(frameDoc);
              offsets.set(frameDoc, { dx, dy });
              queue.push({ root: frameDoc, dx, dy });
            }
          }
        } catch (_) {}
      }
    }

    deepRootsCache = { at: now, roots, offsets };
    return deepRootsCache;
  }

  function queryAllDeep(selector) {
    const cache = collectDeepRoots();
    const out = [];
    const seen = new Set();
    for (let i = 0; i < cache.roots.length; i++) {
      const root = cache.roots[i];
      if (!root || typeof root.querySelectorAll !== "function") continue;
      let list;
      try {
        list = root.querySelectorAll(selector);
      } catch (_) {
        continue;
      }
      if (!list || !list.length) continue;
      for (let j = 0; j < list.length; j++) {
        const el = list[j];
        if (!el || seen.has(el)) continue;
        seen.add(el);
        out.push(el);
      }
    }
    return out;
  }

  function frameOffsetFor(el) {
    try {
      const doc = el && el.ownerDocument;
      if (!doc) return { dx: 0, dy: 0 };
      const cache = collectDeepRoots();
      return cache.offsets.get(doc) || { dx: 0, dy: 0 };
    } catch (_) {
      return { dx: 0, dy: 0 };
    }
  }

  function hasActiveVideoOnSearch() {
    const vids = Array.from(queryAllDeep("video"));
    return vids.some((v) => (!v.paused && v.currentTime > 0) || (hoveredVideo && v === hoveredVideo));
  }

  function parseIsoDuration(str) {
    if (!str) return "";
    const match = str.match(/P(?:([0-9]+)D)?T?(?:([0-9]+)H)?(?:([0-9]+)M)?(?:([0-9]+(?:\.[0-9]+)?)S)?/i);
    if (!match) return "";
    const days = parseInt(match[1] || "0", 10);
    const hours = parseInt(match[2] || "0", 10) + days * 24;
    const mins = parseInt(match[3] || "0", 10);
    const secs = Math.floor(parseFloat(match[4] || "0"));
    if (hours > 0) {
      return `${hours} hour(s) ${mins} min`;
    }
    if (mins > 0) {
      return `${mins} min ${secs} sec`;
    }
    if (secs > 0) {
      return `${secs} sec`;
    }
    return "";
  }

  function parseIsoDurationSeconds(str) {
    if (!str) return 0;
    const match = str.match(/P(?:([0-9]+)D)?T?(?:([0-9]+)H)?(?:([0-9]+)M)?(?:([0-9]+(?:\.[0-9]+)?)S)?/i);
    if (!match) return 0;
    const days = parseInt(match[1] || "0", 10);
    const hours = parseInt(match[2] || "0", 10);
    const mins = parseInt(match[3] || "0", 10);
    const secs = parseFloat(match[4] || "0");
    return days * 86400 + hours * 3600 + mins * 60 + secs;
  }

  function formatSecondsDuration(sec) {
    if (!sec || isNaN(sec) || sec <= 0) return "";
    const hours = Math.floor(sec / 3600);
    const mins = Math.floor((sec % 3600) / 60);
    const secs = Math.floor(sec % 60);
    if (hours > 0) return `${hours} hour(s) ${mins} min`;
    if (mins > 0) return `${mins} min ${secs} sec`;
    return `${secs} sec`;
  }

  function formatFileSize(bytes) {
    const n = Number(bytes);
    if (!Number.isFinite(n) || n <= 0) return "";
    const units = ["B", "KB", "MB", "GB", "TB", "PB"];
    let value = n;
    let unitIdx = 0;
    while (value >= 1024 && unitIdx < units.length - 1) {
      value /= 1024;
      unitIdx++;
    }
    const decimals = value >= 100 ? 0 : value >= 10 ? 1 : 2;
    const formatted = parseFloat(value.toFixed(decimals));
    return `${formatted} ${units[unitIdx]}`;
  }

  function formatClockDuration(sec) {
    const n = Number(sec);
    if (!Number.isFinite(n) || n <= 0) return "";
    const total = Math.floor(n);
    if (total <= 0) return "";
    const hours = Math.floor(total / 3600);
    const mins = Math.floor((total % 3600) / 60);
    const secs = total % 60;
    const mm = String(mins).padStart(2, "0");
    const ss = String(secs).padStart(2, "0");
    if (hours > 0) return `${hours}:${mm}:${ss}`;
    return `${mm}:${ss}`;
  }

  function formatBytes(bytes) {
    return formatFileSize(bytes);
  }

  function formatIdmLabel(index, rep, durationStr, pageTitle, sizeStr) {
    const title = cleanTitle(pageTitle);
    const kbps = rep.bandwidth > 0 ? `${Math.floor(rep.bandwidth / 1024)} kbps` : "";
    const q = Math.min(rep.width || rep.height, rep.height || rep.width) || rep.height || 0;
    const isHd = q >= 720;
    const is4k = q >= 2160;
    let qual = "";
    if (is4k) {
      qual = `quality 2160p 4K`;
    } else if (q > 0) {
      qual = `quality ${q}p${isHd ? " HD" : ""}`;
    }
    const details = [durationStr, qual, kbps, sizeStr].filter(Boolean).join(", ");
    return `${title} MP4 file${details ? ", " + details : ""}`;
  }

  function formatDownloadFileName(rep, pageTitle) {
    const q = Math.min(rep.width || rep.height, rep.height || rep.width) || rep.height || rep.width || 0;
    const isHd = q >= 720;
    const qual = q >= 4320 ? "4320p 8K"
      : q >= 2160 ? "2160p 4K"
      : q >= 1440 ? "1440p 2K"
      : q > 0 ? `${q}p${isHd ? " HD" : ""}` : "video";
    return safeFileName(`${cleanTitle(pageTitle)} - ${qual}`, "mp4");
  }

  function safeFileName(title, ext) {
    const raw = decodeHtmlEntities(title || "video").trim();
    const extension = (ext || "mp4").replace(/^\./, "").toLowerCase();

    // Strip existing container/media extensions from the title so we never create double extensions
    let base = raw
      .replace(/\.(mp4|webm|mkv|mov|m4v|avi|flv|wmv|ts|mp3|m4a|aac|opus|ogg|wav|flac|srt|vtt|pdf|zip|rar|7z|exe)$/i, "")
      .replace(/[\\/:*?"<>|]+/g, "-")
      .replace(/[\x00-\x1f\x7f]/g, "")
      .replace(/\s+/g, " ")
      .replace(/^[\s.\-_]+|[\s.\-_]+$/g, "")
      .trim();

    if (base.length > 140) {
      const truncated = base.slice(0, 140);
      const lastSpace = truncated.lastIndexOf(" ");
      base = (lastSpace > 80 ? truncated.slice(0, lastSpace) : truncated).trim();
    }

    if (!base) base = "video";

    const rootName = base.split(".")[0].toUpperCase();
    if (/^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$/.test(rootName)) {
      base = "file_" + base;
    }

    if (base.toLowerCase().endsWith("." + extension)) {
      return base;
    }
    return `${base}.${extension}`;
  }

  const YOUTUBE_ITAGS = {
    // Video + Audio (Muxed Progressive)
    "18": { quality: "360p", format: "MP4", ext: "mp4", kind: "video" },
    "22": { quality: "720p HD", format: "MP4", ext: "mp4", kind: "video" },
    "37": { quality: "1080p HD", format: "MP4", ext: "mp4", kind: "video" },
    "38": { quality: "3072p 4K", format: "MP4", ext: "mp4", kind: "video" },

    // Video Only (MP4 / H.264 / AV1)
    "571": { quality: "4320p 8K", format: "MP4", ext: "mp4", kind: "video" },
    "401": { quality: "2160p 4K", format: "MP4", ext: "mp4", kind: "video" },
    "400": { quality: "1440p 2K", format: "MP4", ext: "mp4", kind: "video" },
    "137": { quality: "1080p HD", format: "MP4", ext: "mp4", kind: "video" },
    "299": { quality: "1080p HD", format: "MP4", ext: "mp4", kind: "video" },
    "312": { quality: "1080p HD", format: "MP4", ext: "mp4", kind: "video" },
    "399": { quality: "1080p HD", format: "MP4", ext: "mp4", kind: "video" },
    "136": { quality: "720p HD", format: "MP4", ext: "mp4", kind: "video" },
    "298": { quality: "720p HD", format: "MP4", ext: "mp4", kind: "video" },
    "311": { quality: "720p HD", format: "MP4", ext: "mp4", kind: "video" },
    "398": { quality: "720p HD", format: "MP4", ext: "mp4", kind: "video" },
    "135": { quality: "480p", format: "MP4", ext: "mp4", kind: "video" },
    "397": { quality: "480p", format: "MP4", ext: "mp4", kind: "video" },
    "134": { quality: "360p", format: "MP4", ext: "mp4", kind: "video" },
    "396": { quality: "360p", format: "MP4", ext: "mp4", kind: "video" },
    "133": { quality: "240p", format: "MP4", ext: "mp4", kind: "video" },
    "395": { quality: "240p", format: "MP4", ext: "mp4", kind: "video" },
    "160": { quality: "144p", format: "MP4", ext: "mp4", kind: "video" },
    "394": { quality: "144p", format: "MP4", ext: "mp4", kind: "video" },

    // Video Only (WebM / VP9)
    "272": { quality: "4320p 8K", format: "WebM", ext: "webm", kind: "video" },
    "313": { quality: "2160p 4K", format: "WebM", ext: "webm", kind: "video" },
    "315": { quality: "2160p 4K", format: "WebM", ext: "webm", kind: "video" },
    "271": { quality: "1440p 2K", format: "WebM", ext: "webm", kind: "video" },
    "308": { quality: "1440p 2K", format: "WebM", ext: "webm", kind: "video" },
    "248": { quality: "1080p HD", format: "WebM", ext: "webm", kind: "video" },
    "303": { quality: "1080p HD", format: "WebM", ext: "webm", kind: "video" },
    "247": { quality: "720p HD", format: "WebM", ext: "webm", kind: "video" },
    "302": { quality: "720p HD", format: "WebM", ext: "webm", kind: "video" },
    "244": { quality: "480p", format: "WebM", ext: "webm", kind: "video" },
    "243": { quality: "360p", format: "WebM", ext: "webm", kind: "video" },
    "242": { quality: "240p", format: "WebM", ext: "webm", kind: "video" },
    "278": { quality: "144p", format: "WebM", ext: "webm", kind: "video" },

    // Audio Only
    "140": { quality: "128 kbps", format: "M4A", ext: "m4a", kind: "music" },
    "141": { quality: "256 kbps", format: "M4A", ext: "m4a", kind: "music" },
    "139": { quality: "48 kbps", format: "M4A", ext: "m4a", kind: "music" },
    "251": { quality: "160 kbps", format: "Opus", ext: "webm", kind: "music" },
    "250": { quality: "70 kbps", format: "Opus", ext: "webm", kind: "music" },
    "249": { quality: "50 kbps", format: "Opus", ext: "webm", kind: "music" }
  };

  function getYoutubeInfo(url) {
    try {
      if (!url.includes("videoplayback") && !urlHostMatches(url, "googlevideo.com")) return null;
      const itagMatch = url.match(/[?&/]itag[=/](\d+)/);
      const itag = itagMatch ? itagMatch[1] : "";
      if (itag && YOUTUBE_ITAGS[itag]) {
        return YOUTUBE_ITAGS[itag];
      }
      const qMatch = url.match(/[?&/]quality_label[=/]([0-9]+p[0-9]*)/i);
      const mimeMatch = url.match(/[?&/]mime[=/]([a-zA-Z0-9%_-]+)/i);
      const mime = mimeMatch ? decodeURIComponent(mimeMatch[1]).toLowerCase() : "";
      const isAudio = mime.startsWith("audio");
      const isWebm = mime.includes("webm");
      const ext = isAudio ? (isWebm ? "webm" : "m4a") : (isWebm ? "webm" : "mp4");
      const quality = qMatch ? qMatch[1] : (isAudio ? "Audio" : "Video");
      return {
        quality,
        format: ext.toUpperCase(),
        ext,
        kind: isAudio ? "music" : "video"
      };
    } catch (_) {
      return null;
    }
  }

  function getYoutubeSize(url) {
    try {
      const clenMatch = url.match(/[?&/]clen[=/](\d+)/);
      if (clenMatch) {
        const val = parseInt(clenMatch[1], 10);
        if (val > 0) return val;
      }
    } catch (_) {}
    return 0;
  }

  let cachedYtData = null;
  window.addEventListener("gannet:yt-data-ready", () => {
    try {
      const raw = document.documentElement.getAttribute("data-gannet-yt");
      if (raw) {
        cachedYtData = JSON.parse(raw);
        clearStreams();
        scan();
        refreshStreams();
      }
    } catch (_) {}
  });

  function getYouTubeFormats() {
    try {
      const isYt = hostMatches(location.hostname, "youtube.com") || location.hostname === "youtu.be";
      if (!isYt) return null;
      const isWatch = location.pathname.startsWith("/watch") || location.pathname.startsWith("/shorts") || location.pathname.startsWith("/live") || document.querySelector("video");
      if (!isWatch) return null;

      const currentVideoId = getYouTubeVideoId();

      let summary = cachedYtData;
      if (summary && summary.videoId && currentVideoId && summary.videoId !== currentVideoId) {
        summary = null;
        cachedYtData = null;
      }
      if (!summary) {
        try {
          const raw = document.documentElement.getAttribute("data-gannet-yt");
          if (raw) {
            const parsed = JSON.parse(raw);
            if (!currentVideoId || !parsed.videoId || parsed.videoId === currentVideoId) {
              summary = parsed;
              cachedYtData = parsed;
            }
          }
        } catch (_) {}
      }
      if (!summary) {
        try {
          if (typeof window !== "undefined" && window.ytInitialPlayerResponse && window.ytInitialPlayerResponse.streamingData) {
            const pr = window.ytInitialPlayerResponse;
            const vid = pr.videoDetails && pr.videoDetails.videoId;
            if (!currentVideoId || vid === currentVideoId) {
              summary = {
                videoId: vid || currentVideoId,
                title: (pr.videoDetails && pr.videoDetails.title) || document.title,
                duration: parseInt((pr.videoDetails && pr.videoDetails.lengthSeconds) || "0", 10) || 0,
                adaptive: pr.streamingData.adaptiveFormats || [],
                formats: pr.streamingData.formats || [],
                captions: (pr.captions && pr.captions.playerCaptionsTracklistRenderer && pr.captions.playerCaptionsTracklistRenderer.captionTracks) || []
              };
            }
          }
        } catch (_) {}
      }
      if (!summary) {
        try {
          for (const s of document.scripts) {
            const text = s.textContent || "";
            const idx = text.indexOf("ytInitialPlayerResponse = ");
            if (idx >= 0) {
              const sub = text.slice(idx + 26);
              let depth = 0;
              let endIdx = -1;
              for (let i = 0; i < sub.length; i++) {
                if (sub[i] === "{") depth++;
                else if (sub[i] === "}") {
                  depth--;
                  if (depth === 0) { endIdx = i; break; }
                }
              }
              if (endIdx > 0) {
                const parsed = JSON.parse(sub.slice(0, endIdx + 1));
                const vid = parsed && parsed.videoDetails && parsed.videoDetails.videoId;
                if (parsed && parsed.streamingData && (!currentVideoId || vid === currentVideoId)) {
                  summary = {
                    videoId: vid || currentVideoId,
                    title: (parsed.videoDetails && parsed.videoDetails.title) || document.title,
                    duration: parseInt((parsed.videoDetails && parsed.videoDetails.lengthSeconds) || "0", 10) || 0,
                    adaptive: parsed.streamingData.adaptiveFormats || [],
                    formats: parsed.streamingData.formats || [],
                    captions: (parsed.captions && parsed.captions.playerCaptionsTracklistRenderer && parsed.captions.playerCaptionsTracklistRenderer.captionTracks) || []
                  };
                  break;
                }
              }
            }
          }
        } catch (_) {}
      }

      const title = (summary && summary.videoId === currentVideoId && summary.title && summary.title !== "video")
        ? cleanTitle(summary.title)
        : getYouTubeTitle();

      let duration = (summary && summary.duration) || 0;
      if (!duration) {
        const activeVideo = document.querySelector("ytd-reel-video-renderer[is-active] video") || document.querySelector("video");
        if (activeVideo && activeVideo.duration > 0) {
          duration = Math.round(activeVideo.duration);
        }
      }

      const adaptive = (summary && summary.adaptive) || [];
      const formats = (summary && summary.formats) || [];
      const all = [...formats, ...adaptive];

      // Audio candidate for size computation
      let audioBytes = 0;
      const audioCand = all.find((f) => (f.mimeType || "").startsWith("audio"));
      if (audioCand && audioCand.contentLength) {
        audioBytes = parseInt(audioCand.contentLength, 10) || 0;
      }
      if (!audioBytes && duration > 0) {
        audioBytes = Math.round((128000 * duration) / 8);
      }

      const results = [];

      // Helper to identify video formats
      function isVideoFormat(f) {
        if (!f) return false;
        const mime = (f.mimeType || "").toLowerCase();
        if (mime.startsWith("audio/")) return false;
        return mime.startsWith("video/") || Boolean(f.qualityLabel) || (f.height > 0) || (f.width > 0);
      }

      // Helper to extract vertical resolution standard (works for 16:9, portrait Shorts, and ultrawide)
      function getFormatRes(f) {
        if (f.qualityLabel) {
          const m = String(f.qualityLabel).match(/^(\d+)p/i);
          if (m) return parseInt(m[1], 10);
        }
        if (f.height && f.width) {
          return Math.min(f.height, f.width);
        }
        if (f.height) return f.height;
        if (f.width) return f.width;
        return 0;
      }

      const videoFormats = all.filter(isVideoFormat);

      // Supported standard tiers from 8K down to 144p
      const ALL_TIERS = [
        { res: 4320, label: "4320p 8K", isHd: true, kbps: 25000 },
        { res: 2160, label: "2160p 4K", isHd: true, kbps: 15000 },
        { res: 1440, label: "1440p 2K", isHd: true, kbps: 6000 },
        { res: 1080, label: "1080p HD", isHd: true, kbps: 2800 },
        { res: 720, label: "720p HD", isHd: true, kbps: 1600 },
        { res: 480, label: "480p", isHd: false, kbps: 800 },
        { res: 360, label: "360p", isHd: false, kbps: 450 },
        { res: 240, label: "240p", isHd: false, kbps: 250 },
        { res: 144, label: "144p", isHd: false, kbps: 120 }
      ];

      let candidateTiers = [];

      if (videoFormats.length > 0) {
        // Collect exact video formats matching each tier
        candidateTiers = ALL_TIERS.filter((tier) => {
          return videoFormats.some((f) => {
            const r = getFormatRes(f);
            if (r === tier.res) return true;
            if (f.qualityLabel && f.qualityLabel.toLowerCase().startsWith(tier.res + "p")) return true;
            return false;
          });
        });
      } else {
        // Metadata not loaded yet: inspect active on-page video element resolution
        const activeVideo = document.querySelector("ytd-reel-video-renderer[is-active] video") || document.querySelector("video");
        const detectedH = activeVideo && (activeVideo.videoHeight || activeVideo.videoWidth)
          ? Math.min(activeVideo.videoWidth || activeVideo.videoHeight, activeVideo.videoHeight || activeVideo.videoWidth)
          : 0;
        const maxRes = detectedH > 0 ? detectedH : 1080;
        candidateTiers = ALL_TIERS.filter((tier) => tier.res <= maxRes && tier.res >= 360);
      }

      for (const tier of candidateTiers) {
        const matches = videoFormats.filter((f) => {
          const r = getFormatRes(f);
          if (r === tier.res) return true;
          if (f.qualityLabel && f.qualityLabel.toLowerCase().startsWith(tier.res + "p")) return true;
          return false;
        });

        let sizeBytes = 0;
        let ext = "mp4";
        let formatExt = "MP4";

        if (matches.length > 0) {
          // Prefer MP4 container; fallback to WebM
          const mp4 = matches.find((f) => (f.mimeType || "").includes("mp4")) || matches[0];
          const isMp4 = (mp4.mimeType || "").includes("mp4");
          ext = isMp4 ? "mp4" : "webm";
          formatExt = isMp4 ? "MP4" : "WebM";
          const rawVideoBytes = parseInt(mp4.contentLength || "0", 10) || 0;
          if (rawVideoBytes > 0) {
            sizeBytes = rawVideoBytes + (audioBytes > 0 ? audioBytes : 0);
          } else if (mp4.bitrate && duration > 0) {
            sizeBytes = Math.round(((mp4.bitrate + 128000) * duration) / 8);
          }
        } else if (duration > 0) {
          sizeBytes = Math.round(((tier.kbps * 1000) * duration) / 8);
        }

        const qualText = tier.label;
        const sizeStr = sizeBytes > 0 ? formatBytes(sizeBytes) : "";
        results.push({
          quality: qualText,
          format: formatExt,
          ext,
          kind: "video",
          mediaType: "both",
          size: sizeBytes,
          sizeStr,
          targetQuality: String(tier.res),
          name: `${title} - ${qualText} (${formatExt}) [Video + Audio]${sizeStr ? ", " + sizeStr : ""}`,
          downloadFileName: safeFileName(`${title} - ${qualText}`, "mp4")
        });
      }

      // Audio track
      let aBytes = audioBytes;
      if (!aBytes && duration > 0) aBytes = Math.round((128000 * duration) / 8);
      const aSizeStr = aBytes > 0 ? formatBytes(aBytes) : "";
      results.push({
        quality: "128 kbps",
        format: "M4A",
        ext: "m4a",
        kind: "music",
        mediaType: "audio",
        size: aBytes,
        sizeStr: aSizeStr,
        targetQuality: "audio",
        name: `${title} - 128 kbps (M4A) [Audio only]${aSizeStr ? ", " + aSizeStr : ""}`,
        downloadFileName: safeFileName(title, "m4a")
      });

      // Subtitle / Caption tracks
      if (summary && Array.isArray(summary.captions)) {
        summary.captions.forEach((cap) => {
          if (!cap || !cap.baseUrl) return;
          const lang = (cap.name && (cap.name.simpleText || cap.name.runs?.[0]?.text)) || cap.languageCode || "English";
          const subUrl = cap.baseUrl.includes("fmt=") ? cap.baseUrl : `${cap.baseUrl}&fmt=vtt`;
          results.push({
            quality: lang,
            format: "VTT",
            ext: "vtt",
            kind: "sub",
            mediaType: "sub",
            size: 0,
            sizeStr: "",
            targetQuality: "sub",
            name: `${title} - ${lang} [Subtitle/VTT]`,
            downloadFileName: safeFileName(`${title} - ${lang}`, "vtt"),
            urlOverride: subUrl
          });
        });
      }

      return results;
    } catch (_) {
      return null;
    }
  }

  function mediaKey(url, stream) {
    try {
      const itagMatch = url.match(/[?&/]itag[=/](\d+)/);
      const idMatch = url.match(/[?&/]id[=/]([a-zA-Z0-9_-]+)/);
      const itag = itagMatch ? itagMatch[1] : "";
      const id = idMatch ? idMatch[1] : "";
      if (itag) return `yt:${id}:${itag}`;

      const u = new URL(url);
      return `${stream || "prog"}:${u.origin}${u.pathname}`;
    } catch (_) {
      return url;
    }
  }

  function extractMediaIdentifier(url) {
    if (!url || typeof url !== "string") return null;
    // Twitter / X: extract snowflake media ID (10-25 digits)
    const twMatch = url.match(/\/(?:amplify_video|ext_tw_video|amplify_video_thumb|ext_tw_video_thumb)\/([0-9]{10,25})/i);
    if (twMatch) return { platform: "twitter", id: twMatch[1] };

    // YouTube: extract video ID
    const ytMatch = url.match(/[?&/]id[=/]([a-zA-Z0-9_-]{11})/);
    if (ytMatch) return { platform: "youtube", id: ytMatch[1] };

    // Reddit: extract reddit video ID
    const redditMatch = url.match(/v\.redd\.it\/([a-zA-Z0-9_-]+)/i);
    if (redditMatch) return { platform: "reddit", id: redditMatch[1] };

    return null;
  }

  function findVideoByExactSrc(url) {
    if (!url) return null;
    const videos = Array.from(queryAllDeep("video"));
    for (const v of videos) {
      if (v.src === url || v.currentSrc === url) return v;
      const sources = typeof v.querySelectorAll === "function" ? v.querySelectorAll("source") : [];
      for (const s of sources) {
        if (s.src === url) return v;
      }
    }
    return null;
  }

  function isHlsAudioTrackUrl(rawUrl) {
    try {
      const pathname = new URL(rawUrl, location.href).pathname.toLowerCase();
      return /(?:^|\/)(?:audio|audio[-_]only)(?:\/|\.|$)/i.test(pathname);
    } catch (_) {
      return /(?:^|\/)(?:audio|audio[-_]only)(?:\/|\.|$)/i.test(String(rawUrl || "").toLowerCase());
    }
  }

  function findVideoForStream(url) {
    if (!url) return null;
    const videos = Array.from(queryAllDeep("video"));
    if (!videos.length) return null;

    // 1. Direct src or source match
    const exactMatch = findVideoByExactSrc(url);
    if (exactMatch) return exactMatch;

    const info = extractMediaIdentifier(url);
    if (info) {
      if (info.platform === "twitter") {
        // Match against video poster attribute
        for (const v of videos) {
          const poster = v.getAttribute("poster") || v.poster || "";
          if (poster && poster.includes(info.id)) return v;
        }
        // Match against tweet article containing this video
        const articles = document.querySelectorAll('article[data-testid="tweet"]');
        for (const art of articles) {
          const v = art.querySelector("video");
          if (!v) continue;
          if (art.innerHTML.includes(info.id)) return v;
        }
      } else if (info.platform === "reddit") {
        for (const v of videos) {
          if ((v.src && v.src.includes(info.id)) || (v.poster && v.poster.includes(info.id))) return v;
          const post = v.closest("shreddit-post, [data-testid='post-container']");
          if (post && post.innerHTML.includes(info.id)) return v;
        }
      }
    }

    if (videos.length === 1) return videos[0];
    return null;
  }

  function normalize(raw, hint, options) {
    if (!raw) return null;
    const opts = options && typeof options === "object" ? options : {};
    const base = typeof opts.base === "string" && opts.base ? opts.base : location.href;
    let url;
    try {
      url = new URL(raw, base).href;
    } catch (_) {
      return null;
    }
    if (!/^https?:/i.test(url)) return null;
    if (url.includes("#")) url = url.slice(0, url.indexOf("#"));
    const mime = typeof opts.mime === "string" ? opts.mime.toLowerCase() : "";
    let ext = extOf(url);
    if (!ext && mime) ext = mimeToExt(mime);
    ext = String(ext || "").toLowerCase();
    const hasKnownExt = VIDEO_EXT.has(ext) || AUDIO_EXT.has(ext) || SUB_EXT.has(ext)
      || DOC_EXT.has(ext) || ARCHIVE_EXT.has(ext) || PROGRAM_EXT.has(ext);
    // Disallow HTML embed or watch pages being treated as direct media files
    if (!hasKnownExt && opts.trusted !== true && (/\/(embed|watch|v|shorts)\//i.test(url) || url.includes("/watch?"))) return null;
    try {
      const parsed = new URL(url);
      if (hostMatches(parsed.hostname, "youtube.com") || parsed.hostname === "youtu.be") {
        if (!hostMatches(parsed.hostname, "googlevideo.com") && !parsed.pathname.includes("videoplayback")) {
          return null;
        }
      }
    } catch (_) {}
    if (SKIP_EXT.has(ext)) return null;
    if (mime && (mime.includes("mpegurl") || mime.includes("dash+xml"))) return null;
    const kind = kindOf(url, hint);
    if (!kind) return null;
    if (!hasKnownExt && !url.includes("videoplayback") && !urlHostMatches(url, "cdninstagram.com") && !urlHostMatches(url, "fbcdn.net") && !isTelegramSwUrl(url)) {
      if (!(opts.trusted === true && (kind === "video" || kind === "music"))) {
        return null;
      }
    }
    return { url, kind, name: cleanTitle(document.title) + (ext ? "." + ext : (kind === "music" ? ".mp3" : ".mp4")) };
  }

  function normalizeStream(raw) {
    if (!raw || typeof raw.url !== "string") return null;
    let url;
    try {
      url = new URL(raw.url, location.href).href;
    } catch (_) {
      return null;
    }
    if (!/^https?:/i.test(url)) return null;
    if (url.includes("#")) url = url.slice(0, url.indexOf("#"));
    const stream = raw.stream === "dash" ? "dash" : (raw.stream === "hls" ? "hls" : "");
    // Keep the network tap's file kind: an extensionless .vtt/.pdf URL must
    // still render as a subtitle/document instead of masquerading as video.
    const rawKind = typeof raw.kind === "string" ? raw.kind.trim().toLowerCase() : "";
    const kind = rawKind === "music" || rawKind === "audio" ? "music"
      : rawKind === "sub" || rawKind === "doc" || rawKind === "archive" || rawKind === "file" ? rawKind
      : "video";
    let name = typeof raw.name === "string" ? raw.name.replace(/\.(m3u8|mpd)$/i, "") : "";
    if (!name) name = cleanTitle(document.title);
    const dashVideoId = stream === "dash" && typeof raw.dashVideoId === "string" ? raw.dashVideoId : "";
    const dashAudioId = stream === "dash" && typeof raw.dashAudioId === "string" ? raw.dashAudioId : "";
    const dashTextId = stream === "dash" && typeof raw.dashTextId === "string" ? raw.dashTextId : "";
    return {
      url,
      kind,
      stream,
      size: typeof raw.size === "number" ? raw.size : 0,
      name: name || "video",
      dashVideoId,
      dashAudioId,
      dashTextId,
      key: candidateKey(url, stream, dashVideoId, dashAudioId, dashTextId)
    };
  }

  function candidateKey(url, stream, dashVideoId, dashAudioId, dashTextId) {
    return stream === "dash"
      ? `${url}\n${dashVideoId || ""}\n${dashAudioId || ""}\n${dashTextId || ""}`
      : url;
  }

  function xmlChildren(element, name) {
    return Array.from((element && element.children) || [])
      .filter((child) => child.localName === name);
  }

  function xmlAttr(element, name) {
    return element && element.getAttribute ? element.getAttribute(name) : null;
  }

  function xmlInt(element, name) {
    const value = parseInt(xmlAttr(element, name) || "", 10);
    return Number.isFinite(value) ? value : 0;
  }

  function codecsKind(codecs) {
    const text = (codecs || "").toLowerCase();
    if (/(avc|hvc|hev|vp0?9|av01)/.test(text)) return "video";
    if (/(mp4a|opus|ac-3|ec-3|vorbis)/.test(text)) return "audio";
    if (/(stpp|wvtt|tx3g)/.test(text)) return "text";
    return "";
  }

  function subtitleExtension(mime, codecs) {
    const m = (mime || "").toLowerCase();
    const c = (codecs || "").toLowerCase();
    if (m.includes("ttml") || m.includes("dfxp") || /\bstpp\b/.test(c)) return "ttml";
    if (m.includes("subrip") || m.includes("srt")) return "srt";
    if (m.includes("vtt") || /\bwvtt\b/.test(c)) return "vtt";
    return "vtt";
  }

  // ISO-639 codes from the manifest are not user-facing; "en" becomes English.
  function languageLabel(code) {
    const raw = String(code || "").trim();
    if (!raw) return "";
    const tag = raw.split(/[-_]/)[0].toLowerCase();
    try {
      const names = new Intl.DisplayNames(["en"], { type: "language" });
      const label = names.of(tag);
      return label && label.toLowerCase() !== tag ? label : raw;
    } catch (_) {
      return raw;
    }
  }

  function dashTextLabel(representation, adaptation) {
    for (const element of [xmlChildren(representation, "Label")[0], xmlChildren(adaptation, "Label")[0]]) {
      const text = element && typeof element.textContent === "string" ? element.textContent.trim() : "";
      if (text) return text;
    }
    return "";
  }

  function parseDashManifest(text) {
    let doc;
    try {
      doc = new DOMParser().parseFromString(text, "application/xml");
    } catch (_) {
      return null;
    }
    if (!doc || doc.getElementsByTagName("parsererror").length) return null;
    const mpd = doc.documentElement;
    if (!mpd || mpd.localName !== "MPD") return null;
    const durationRaw = xmlAttr(mpd, "mediaPresentationDuration") || "";
    const period = xmlChildren(mpd, "Period")[0];
    if (!period) return null;
    // Some providers leave mediaPresentationDuration off and put the length on
    // the Period instead. Prefer the MPD value, then the period, never the
    // <video> element (which may be showing a short ad while the manifest is
    // the full episode).
    const periodDurationRaw = xmlAttr(period, "duration") || "";
    const mpdDurationSec = parseIsoDurationSeconds(durationRaw);
    const periodDurationSec = parseIsoDurationSeconds(periodDurationRaw);
    const durationSec = mpdDurationSec > 0 ? mpdDurationSec : periodDurationSec;
    const durationStr = parseIsoDuration(mpdDurationSec > 0 ? durationRaw : periodDurationRaw);
    const periodProtected = xmlChildren(period, "ContentProtection").length > 0;
    const videos = [];
    const audios = [];
    const texts = [];
    for (const adaptation of xmlChildren(period, "AdaptationSet")) {
      const adaptationProtected = periodProtected
        || xmlChildren(adaptation, "ContentProtection").length > 0;
      const contentType = (xmlAttr(adaptation, "contentType") || "").trim().toLowerCase();
      const mainRole = xmlChildren(adaptation, "Role").some(
        (role) => (xmlAttr(role, "value") || "").toLowerCase() === "main"
      );
      const subtitleRole = xmlChildren(adaptation, "Role").some(
        (role) => /^(subtitle|caption|forced[-_]?subtitle)$/i.test((xmlAttr(role, "value") || "").trim())
      );
      const adaptationMime = (xmlAttr(adaptation, "mimeType") || "").toLowerCase();
      const adaptationCodecs = xmlAttr(adaptation, "codecs") || "";
      const adaptationWidth = xmlInt(adaptation, "width");
      const adaptationHeight = xmlInt(adaptation, "height");
      const adaptationText = contentType === "text"
        || adaptationMime.startsWith("text/")
        || adaptationMime.includes("ttml")
        || /\b(stpp|wvtt|tx3g)\b/i.test(adaptationCodecs)
        || subtitleRole;
      for (const representation of xmlChildren(adaptation, "Representation")) {
        const id = xmlAttr(representation, "id");
        if (!id) continue;
        const mime = (xmlAttr(representation, "mimeType") || adaptationMime).toLowerCase();
        const codecs = xmlAttr(representation, "codecs") || adaptationCodecs;
        const kind = contentType
          || (mime.startsWith("video/") ? "video" : mime.startsWith("audio/") ? "audio" : codecsKind(codecs));
        const protectedTrack = adaptationProtected
          || xmlChildren(representation, "ContentProtection").length > 0;
        if (adaptationText || kind === "text") {
          texts.push({
            id,
            bandwidth: xmlInt(representation, "bandwidth"),
            mimeType: mime,
            codecs,
            lang: (xmlAttr(representation, "lang") || xmlAttr(adaptation, "lang") || "").trim(),
            label: dashTextLabel(representation, adaptation),
            extension: subtitleExtension(mime, codecs),
            protected: protectedTrack
          });
          continue;
        }
        if (kind !== "video" && kind !== "audio") continue;
        const item = {
          id,
          bandwidth: xmlInt(representation, "bandwidth"),
          width: xmlInt(representation, "width") || adaptationWidth,
          height: xmlInt(representation, "height") || adaptationHeight,
          isMain: kind === "audio" && mainRole,
          protected: protectedTrack
        };
        if (kind === "video") videos.push(item);
        else audios.push(item);
      }
    }
    videos.sort((a, b) => a.bandwidth - b.bandwidth);
    audios.sort((a, b) => (Number(b.isMain) - Number(a.isMain)) || (b.bandwidth - a.bandwidth));
    return {
      durationStr,
      durationSec,
      videos,
      audios,
      texts,
      audio: audios.find((item) => !item.protected) || null
    };
  }

  function collect() {
    const found = new Map();

    if (isWhatsAppPage) {
      queryAllDeep("video").forEach((el) => {
        const src = el.currentSrc || el.getAttribute("src");
        if (src && src.startsWith("blob:")) {
          const directKey = "whatsapp-blob:" + src;
          if (!found.has(directKey)) {
            const dur = formatSecondsDuration(el.duration);
            const height = el.videoHeight || 0;
            const qual = height > 0 ? `quality ${height}p${height >= 720 ? " HD" : ""}` : "";
            const details = [dur, qual].filter(Boolean).join(", ");
            const name = `WhatsApp Video MP4 [Decrypted]${details ? ", " + details : ""}`;
            found.set(directKey, {
              url: src,
              kind: "video",
              stream: "",
              key: directKey,
              targetVideo: el,
              name,
              mediaType: "both",
              downloadFileName: "WhatsApp Video.mp4",
              autoCheck: true
            });
          }
        }
      });
      return [...found.values()];
    }

    // The longest DASH manifest owns the default selection (see requestMeasurements).
    const longestDash = longestDashManifestUrl();

    // YouTube rich formats handler: directly parse available video/audio streams with resolutions and sizes
    if (hostMatches(location.hostname, "youtube.com") || location.hostname === "youtu.be") {
      const ytFormats = getYouTubeFormats();
      if (ytFormats && ytFormats.length) {
        ytFormats.forEach((item, index) => {
          const isOverride = Boolean(item.urlOverride);
          const key = isOverride ? `yt-sub:${item.urlOverride}` : `yt:${item.targetQuality}:${item.ext}`;
          found.set(key, {
            url: item.urlOverride || location.href,
            kind: item.kind,
            mediaType: item.mediaType || (item.kind === "music" ? "audio" : "both"),
            stream: isOverride ? "" : "youtube",
            size: item.size,
            quality: item.quality || "",
            format: item.format || "",
            name: item.name,
            downloadFileName: item.downloadFileName,
            dashVideoId: isOverride ? "" : item.targetQuality,
            dashAudioId: "",
            key,
            autoCheck: index === 0
          });
        });
        return [...found.values()];
      }
    }

    let directIndex = 0;
    const add = (raw, hint, options) => {
      const item = normalize(raw, hint, options);
      if (!item) return;
      const key = mediaKey(item.url, item.stream || "");
      if (found.has(key)) return;
      found.set(key, { ...item, key });
    };

    queryAllDeep("video, audio").forEach((el) => {
      if (isSearchEngine() && el.paused && el.currentTime === 0 && (!hoveredVideo || el !== hoveredVideo)) {
        return;
      }
      const hint = el.tagName === "AUDIO" ? "audio" : "video";
      let elBase = location.href;
      try {
        if (el && el.ownerDocument && el.ownerDocument.baseURI) {
          elBase = el.ownerDocument.baseURI;
        }
      } catch (_) {}
      const src = el.currentSrc || el.getAttribute("src");
      const isWhatsApp = hostMatches(location.hostname, "whatsapp.com") || hostMatches(location.hostname, "whatsapp.net");
      if (src && isWhatsApp && src.startsWith("blob:")) {
        const directKey = "whatsapp-blob:" + src;
        if (!found.has(directKey)) {
          const title = getMediaTitle(el) || (hint === "audio" ? "WhatsApp Audio" : "WhatsApp Video");
          const ext = hint === "audio" ? "ogg" : "mp4";
          const formatExt = ext.toUpperCase();
          const dur = formatSecondsDuration(el.duration);
          const height = el.videoHeight || 0;
          const qual = height > 0 ? `quality ${height}p${height >= 720 ? " HD" : ""}` : "";
          const details = [dur, qual].filter(Boolean).join(", ");
          const name = `${title} ${formatExt} [Decrypted]${details ? ", " + details : ""}`;
          found.set(directKey, {
            url: src,
            kind: hint === "audio" ? "audio" : "video",
            stream: "",
            key: directKey,
            targetVideo: el,
            name,
            mediaType: hint === "audio" ? "audio" : "both",
            downloadFileName: safeFileName(title, ext),
            autoCheck: true
          });
        }
      } else if (src && !src.startsWith("blob:") && !src.startsWith("data:")) {
        const item = normalize(src, hint, { trusted: true, base: elBase });
        const directKey = item ? mediaKey(item.url, item.stream || "") : "";
        if (item && !found.has(directKey)) {
          const tgInfo = parseTelegramStreamInfo(src);
          const dur = formatSecondsDuration(el.duration);
          const height = el.videoHeight || 0;
          const qualText = height > 0 ? `${height}p${height >= 720 ? " HD" : ""}` : "";
          const qual = qualText ? `quality ${qualText}` : "";
          const ext = extOf(src) || (hint === "audio" ? "mp3" : "mp4");
          const formatExt = ext.toUpperCase();
          const title = getMediaTitle(el);
          const isAudio = hint === "audio";
          const mediaType = isAudio ? "audio" : "both";
          const typeTag = isAudio ? "[Audio only]" : "[Video + Audio]";
          const sizeVal = (tgInfo && tgInfo.size > 0) ? tgInfo.size : 0;
          const sizeStr = sizeVal > 0 ? formatBytes(sizeVal) : "";
          const details = [dur, qual, sizeStr].filter(Boolean).join(", ");
          const name = `${title} ${formatExt} file ${typeTag}${details ? ", " + details : ""}`;
          directIndex++;
          found.set(directKey, {
            ...item,
            key: directKey,
            targetVideo: el,
            name,
            quality: qualText,
            format: formatExt,
            size: sizeVal,
            mediaType,
            downloadFileName: safeFileName(`${title}${qual ? " - " + qual : ""}`, ext),
            autoCheck: true
          });
        }
      }
      el.querySelectorAll("source").forEach((s) => {
        const sSrc = s.getAttribute("src");
        if (sSrc && !sSrc.startsWith("blob:") && !sSrc.startsWith("data:")) {
          add(sSrc, hint, { trusted: true, mime: s.getAttribute("type") || "", base: elBase });
        }
      });
      el.querySelectorAll("track").forEach((tr) => {
        const src = tr.getAttribute("src");
        if (src && !src.startsWith("blob:") && !src.startsWith("data:")) {
          try {
            const trUrl = new URL(src, elBase).href;
            const lang = tr.getAttribute("label") || tr.getAttribute("srclang") || "Subtitles";
            const ext = extOf(trUrl) || "srt";
            const title = getMediaTitle(el);
            const key = `track:${trUrl}`;
            if (!found.has(key)) {
              found.set(key, {
                url: trUrl,
                kind: "sub",
                mediaType: "sub",
                stream: "",
                name: `${title} - ${lang} [${ext.toUpperCase()} Subtitle]`,
                downloadFileName: safeFileName(`${title} - ${lang}`, ext),
                size: 0,
                key,
                autoCheck: false
              });
            }
          } catch (_) {}
        }
      });
    });

    document.querySelectorAll('meta[property], meta[name]').forEach((meta) => {
      const key = (meta.getAttribute("property") || meta.getAttribute("name") || "").toLowerCase();
      if (!MEDIA_META.includes(key)) return;
      const hint = key.includes("audio") ? "audio" : "video";
      const content = meta.getAttribute("content");
      if (content && !content.startsWith("blob:") && !content.startsWith("data:")) {
        add(content, hint);
      }
    });

    document.querySelectorAll("a[href]").forEach((a) => {
      if (isSearchEngine()) return; // Never harvest external web search result links as download candidates
      const href = a.getAttribute("href");
      // Block script-capable schemes, case/whitespace-insensitively: checking
      // javascript: alone misses data:/vbscript: (CodeQL
      // js/incomplete-url-scheme-check). The http(s) allowlist below remains
      // the authoritative gate for harvesting.
      const hrefProbe = href ? href.trim().toLowerCase() : "";
      if (!href || hrefProbe.startsWith("javascript:") || hrefProbe.startsWith("data:") || hrefProbe.startsWith("vbscript:") || href.startsWith("#")) return;
      const ext = extOf(href);
      const isDownload = a.hasAttribute("download");
      const isMedia = VIDEO_EXT.has(ext) || AUDIO_EXT.has(ext);
      const isSub = SUB_EXT.has(ext);
      const isDoc = DOC_EXT.has(ext);
      const isArchive = ARCHIVE_EXT.has(ext);
      const isProgram = PROGRAM_EXT.has(ext);

      if (isMedia || isSub || isDoc || isArchive || isProgram || (isDownload && ext)) {
        try {
          const absUrl = new URL(href, location.href).href;
          if (absUrl.startsWith("http://") || absUrl.startsWith("https://")) {
            const kind = isSub ? "sub" : isDoc ? "doc" : isArchive ? "archive" : isProgram ? "file" : isMedia ? kindOf(absUrl, "") : "file";
            const mediaType = isSub ? "sub" : isDoc ? "doc" : isArchive ? "archive" : isProgram ? "file" : isMedia ? (kind === "music" ? "audio" : "both") : "file";
            const rawText = (a.innerText || a.getAttribute("download") || a.getAttribute("title") || "").trim();
            let urlFileName = "";
            try {
              const p = new URL(absUrl);
              const qKeys = ["filename", "file_name", "file", "name", "fn", "f", "doc"];
              for (const k of qKeys) {
                const v = p.searchParams.get(k);
                if (v && v.length > 2) {
                  urlFileName = decodeURIComponent(v.split(/[\\/]/).pop() || "");
                  break;
                }
              }
              if (!urlFileName) {
                urlFileName = decodeURIComponent(p.pathname.split("/").filter(Boolean).pop() || "");
              }
            } catch (_) {
              urlFileName = "file";
            }
            const cleanBase = cleanTitle(rawText || urlFileName.replace(/\.[a-z0-9]+$/i, "")) || "file";
            const tag = isSub ? (ext === "srt" ? "[Subtitle/SRT]" : "[Subtitle]") : isDoc ? "[Document]" : isArchive ? "[Archive]" : isProgram ? "[Program]" : isMedia ? (kind === "music" ? "[Audio only]" : "[Video + Audio]") : "[File]";
            const key = `link:${absUrl}`;
            if (!found.has(key) && !found.has(absUrl)) {
              found.set(key, {
                url: absUrl,
                kind,
                mediaType,
                stream: "",
                name: `${cleanBase} ${ext ? ext.toUpperCase() : "FILE"} ${tag}`,
                quality: "",
                format: (ext || "file").toUpperCase(),
                downloadFileName: safeFileName(cleanBase, ext || "bin"),
                size: 0,
                key,
                autoCheck: false
              });
            }
          }
        } catch (_) {}
      }
    });

    // Check known media platforms ONLY IF on an actual video permalink AND no direct streams were found yet
    const platformVideo = queryAllDeep("video")[0];
    if (isPlatformPermalink() && platformVideo && found.size === 0) {
      const pKey = `platform:${location.href}`;
      if (!found.has(pKey)) {
        const title = getMediaTitle(platformVideo);
        let targetUrl = location.href;
        if (hostMatches(location.hostname, "netflix.com")) {
          const match = location.pathname.match(/\/(?:watch|title)\/(\d+)/);
          if (match) {
            targetUrl = `https://www.netflix.com/title/${match[1]}`;
          }
        }
        const isDrm = hostMatches(location.hostname, "netflix.com");
        found.set(pKey, {
          url: targetUrl,
          stream: isDrm ? "drm" : "ytdl",
          kind: "video",
          mediaType: "both",
          size: 0,
          quality: isDrm ? "DRM" : "Best",
          format: "MP4",
          name: isDrm ? `🔒 ${title} (Protected DRM Stream)` : `${title} - Best Quality (MP4) [Video + Audio]`,
          downloadFileName: safeFileName(title, "mp4"),
          dashVideoId: "best",
          key: pKey,
          isDrmProtected: isDrm,
          autoCheck: !isDrm
        });
      }
    }

    const knownHlsSubUrls = new Set();
    const knownHlsRenditionUrls = new Set();
    for (const [_, variants] of hlsManifests.entries()) {
      if (Array.isArray(variants)) {
        for (const v of variants) {
          const isRendition = Boolean(v.isSubtitle || v.isAudioOnly);
          if (v.url) {
            knownHlsSubUrls.add(v.url);
            try { knownHlsSubUrls.add(new URL(v.url).pathname); } catch (_) {}
            if (isRendition) {
              knownHlsRenditionUrls.add(v.url);
              try { knownHlsRenditionUrls.add(new URL(v.url).pathname); } catch (_) {}
            }
          }
          if (v.audioUrl) {
            knownHlsSubUrls.add(v.audioUrl);
            try { knownHlsSubUrls.add(new URL(v.audioUrl).pathname); } catch (_) {}
            knownHlsRenditionUrls.add(v.audioUrl);
            try { knownHlsRenditionUrls.add(new URL(v.audioUrl).pathname); } catch (_) {}
          }
        }
      }
    }

    for (const raw of networkItems) {
      if (isSearchEngine() && !hasActiveVideoOnSearch()) {
        continue;
      }
      const base = normalizeStream(raw);
      if (!base) continue;
      if (base.stream !== "hls" && base.stream !== "dash" && isMediaFragment(base.url)) continue;
      let basePathname = "";
      try { basePathname = new URL(base.url).pathname; } catch (_) {}
      if (knownHlsRenditionUrls.has(base.url) || (basePathname && knownHlsRenditionUrls.has(basePathname))) continue;
      const isKnownHlsManifest = base.stream === "hls" && hlsManifests.has(base.url);
      if (!isKnownHlsManifest && (knownHlsSubUrls.has(base.url) || (basePathname && knownHlsSubUrls.has(basePathname)))) continue;
      if (base.stream === "dash") {
        const manifest = dashManifests.get(base.url);
        if (!manifest) {
          // Waiting for background probe to parse manifest
          continue;
        }
        const videoEl = findVideoForStream(base.url) || (isPlatformPermalink() ? pickActiveVideo() : null) || pickActiveVideo() || document.querySelector("video");
        const title = getMediaTitle(videoEl);
        const videos = manifest.videos.filter((rep) => !rep.protected);
        if (videos.length) {
          const audioId = manifest.audio ? manifest.audio.id : "";
          // Manifest duration is authoritative: the page <video> may currently
          // be playing an ad manifest while this is the full episode.
          const rawDur = manifest.durationSec > 0
            ? manifest.durationSec
            : (videoEl && videoEl.duration > 0 ? videoEl.duration : 0);
          const dur = manifest.durationStr || (rawDur > 0 ? formatSecondsDuration(rawDur) : "");
          // The top clear track is measured by the native host; the rest scale by
          // bandwidth ratio. Until the probe lands the label says so, and on
          // failure it omits the size instead of promising the peak-bitrate bound.
          const topRep = videos[videos.length - 1];
          const topKey = measureKey(base.url, topRep.id, audioId);
          const topMeasured = measuredSize(topKey);
          const topMeasuring = measureBusy(topKey);
          videos.forEach((rep, index) => {
            const key = candidateKey(base.url, "dash", rep.id, audioId);
            if (found.has(key)) return;
            const upperBound = (rawDur > 0 && rep.bandwidth > 0) ? Math.round((rep.bandwidth * rawDur) / 8) : 0;
            let sizeBytes = upperBound;
            let sizeStr = "";
            if (topMeasured && topMeasured.bytes > 0) {
              const scaled = rep === topRep
                ? topMeasured.bytes
                : (rep.bandwidth > 0 && topRep.bandwidth > 0)
                  ? Math.round((topMeasured.bytes * rep.bandwidth) / topRep.bandwidth)
                  : 0;
              if (scaled > 0) {
                sizeBytes = scaled;
                sizeStr = `≈ ${formatBytes(scaled)}`;
              }
            } else if (topMeasuring) {
              sizeStr = "size measuring…";
            }
            const hasAudio = Boolean(audioId);
            const typeTag = hasAudio ? "[Video + Audio]" : "[Video (no audio)]";
            const label = `${formatIdmLabel(index, rep, dur, title, sizeStr)} ${typeTag}`;
            const downloadFileName = formatDownloadFileName(rep, title);
            const q = Math.min(rep.width || rep.height, rep.height || rep.width) || rep.height || rep.width || 0;
            const qualText = q >= 4320 ? "4320p 8K"
              : q >= 2160 ? "2160p 4K"
              : q >= 1440 ? "1440p 2K"
              : q > 0 ? `${q}p${q >= 720 ? " HD" : ""}`
              : rep.bandwidth > 0 ? `${Math.round(rep.bandwidth / 1000)} kbps` : "";
            found.set(key, {
              ...base,
              key,
              targetVideo: videoEl,
              name: label,
              quality: qualText,
              format: "MP4",
              height: q,
              downloadFileName,
              mediaType: hasAudio ? "both" : "video",
              size: sizeBytes,
              dashVideoId: rep.id,
              dashAudioId: audioId,
              autoCheck: (!longestDash || base.url === longestDash) && index === videos.length - 1
            });
          });
        } else if (manifest.videos.length > 0) {
          // All video tracks are DRM protected (e.g. Disney+ Widevine)
          const key = `drm:${base.url}`;
          if (!found.has(key)) {
            found.set(key, {
              ...base,
              key,
              targetVideo: videoEl,
              quality: "DRM",
              format: "MP4",
              name: `🔒 ${title} (Protected DRM Stream)`,
              isDrmProtected: true,
              autoCheck: false
            });
          }
        }

        // DASH text tracks live in their own AdaptationSets. They are separate
        // representations on the same MPD URL, so the text id is part of the
        // candidate key and travels to the native host with the row.
        const dashTexts = Array.isArray(manifest.texts) ? manifest.texts.filter((rep) => !rep.protected) : [];
        if (dashTexts.length) {
          const textDur = manifest.durationSec > 0
            ? manifest.durationSec
            : (videoEl && videoEl.duration > 0 ? videoEl.duration : 0);
          dashTexts.forEach((text) => {
            const key = candidateKey(base.url, "dash", "", "", text.id);
            if (found.has(key)) return;
            const subLabel = text.label || languageLabel(text.lang) || "Subtitles";
            const subExt = text.extension || subtitleExtension(text.mimeType, text.codecs);
            const name = `${title} - ${subLabel} [${subExt.toUpperCase()} Subtitle]`;
            const sizeBytes = (textDur > 0 && text.bandwidth > 0)
              ? Math.round((text.bandwidth * textDur) / 8)
              : 0;
            found.set(key, {
              ...base,
              key,
              targetVideo: videoEl,
              kind: "sub",
              mediaType: "sub",
              stream: "dash",
              name,
              quality: subLabel,
              format: subExt.toUpperCase(),
              downloadFileName: safeFileName(`${title} - ${subLabel}`, subExt),
              size: sizeBytes,
              dashVideoId: "",
              dashAudioId: "",
              dashTextId: text.id,
              autoCheck: false
            });
          });
        }
        if (videos.length || manifest.videos.length > 0 || dashTexts.length) continue;
      }

      if (base.stream === "hls") {
        const videoEl = findVideoForStream(base.url) || (isPlatformPermalink() ? pickActiveVideo() : null) || pickActiveVideo() || document.querySelector("video");
        let variants = hlsManifests.get(base.url);
        if (!hlsManifests.has(base.url) && !isHlsAudioTrackUrl(base.url)) {
          const activeDur = (videoEl && Number.isFinite(videoEl.duration) && videoEl.duration > 0) ? videoEl.duration : 0;
          variants = [{
            bandwidth: 0,
            width: 0,
            height: 0,
            qualityP: 0,
            url: base.url,
            audioUrl: "",
            duration: activeDur
          }];
        }
        if (variants && variants.length) {
          const dur = (videoEl && videoEl.duration > 0) ? videoEl.duration : (variants[0].duration || 0);
          const durStr = dur > 0 ? formatSecondsDuration(dur) : "";
          const title = getMediaTitle(videoEl);
          const isSingleMediaVariant = variants.length === 1 && !variants[0].isSubtitle && !variants[0].isAudioOnly && !(variants[0].qualityP || variants[0].height);

          // Same policy as DASH: measure the top video variant once, scale the
          // rest by bandwidth, show "size measuring…" while probing, and no size
          // at all when the probe fails.
          const topVariant = variants.find((v) => v && v.url && !v.isSubtitle && !v.isAudioOnly) || null;
          const topKey = topVariant ? measureKey(topVariant.url, "", topVariant.audioUrl || "") : "";
          const topMeasured = topKey ? measuredSize(topKey) : null;
          const topMeasuring = Boolean(topKey) && measureBusy(topKey);

          variants.forEach((v, index) => {
            if (v.isSubtitle) {
              const key = `hls-sub:${v.url}`;
              if (found.has(key)) return;
              const subLabel = v.subName || "Subtitles";
              const rawExt = extOf(v.url);
              const subExt = rawExt && rawExt !== "m3u8" ? rawExt : "vtt";
              const name = `${title} - ${subLabel} [${subExt.toUpperCase()} Subtitle]`;
              const downloadFileName = safeFileName(`${title} - ${subLabel}`, subExt);
              found.set(key, {
                ...base,
                url: v.url,
                key,
                targetVideo: videoEl,
                kind: "sub",
                mediaType: "sub",
                name,
                quality: subLabel,
                format: subExt.toUpperCase(),
                downloadFileName,
                size: 0,
                stream: "hls",
                dashAudioId: "",
                isDrmProtected: false,
                autoCheck: false
              });
              return;
            }

            if (v.isAudioOnly) {
              const key = `hls-audio:${v.url}`;
              if (found.has(key)) return;
              const kbps = v.bandwidth > 0 ? `${Math.round(v.bandwidth / 1000)} kbps` : "128 kbps";
              const sizeBytes = (dur > 0 && v.bandwidth > 0) ? Math.round((v.bandwidth * dur) / 8) : 0;
              const sizeStr = sizeBytes > 0 ? `up to ${formatBytes(sizeBytes)}` : "";
              const details = [durStr, kbps, sizeStr].filter(Boolean).join(", ");
              const name = `${title} - Audio [Audio only]${details ? ", " + details : ""}`;
              const downloadFileName = safeFileName(`${title} - Audio`, "m4a");
              found.set(key, {
                ...base,
                url: v.url,
                key,
                targetVideo: videoEl,
                kind: "music",
                mediaType: "audio",
                name,
                quality: kbps,
                format: "M4A",
                downloadFileName,
                size: sizeBytes,
                stream: "hls",
                dashAudioId: "",
                isDrmProtected: false,
                autoCheck: false
              });
              return;
            }

            const pageHeight = (isSingleMediaVariant && videoEl && videoEl.videoHeight > 0) ? videoEl.videoHeight : 0;
            const q = v.qualityP || v.height || pageHeight || 0;
            const isHd = q >= 720;
            const is4k = q >= 2160;
            const qual = is4k ? "2160p 4K" : q > 0 ? `${q}p${isHd ? " HD" : ""}` : (v.bandwidth > 0 ? `${Math.round(v.bandwidth / 1000)} kbps` : "");
            const kbps = v.bandwidth > 0 ? `${Math.round(v.bandwidth / 1000)} kbps` : "";
            const upperBound = (dur > 0 && v.bandwidth > 0) ? Math.round((v.bandwidth * dur) / 8) : 0;
            let sizeBytes = upperBound;
            let sizeStr = "";
            if (topMeasured && topMeasured.bytes > 0) {
              const scaled = v === topVariant
                ? topMeasured.bytes
                : (v.bandwidth > 0 && topVariant && topVariant.bandwidth > 0)
                  ? Math.round((topMeasured.bytes * v.bandwidth) / topVariant.bandwidth)
                  : 0;
              if (scaled > 0) {
                sizeBytes = scaled;
                sizeStr = `≈ ${formatBytes(scaled)}`;
              }
            } else if (topMeasuring) {
              sizeStr = "size measuring…";
            }
            const key = `hls:${v.url}`;
            if (found.has(key)) return;

            const hasAudio = Boolean(v.audioUrl || (v.codecs && v.codecs.includes("mp4a")) || (isSingleMediaVariant && !v.codecs));
            const typeTag = hasAudio ? "[Video + Audio]" : "[Video (no audio)]";
            // The delivered container, not the source container: a variant with
            // a separate audio rendition is muxed into MP4, and TS is only kept
            // for a video-only transport stream when the user allows it.
            const rowFormat = mediaPolicyApi.hlsContainerLabel(
              topMeasured && topMeasured.container ? topMeasured.container : "",
              mediaPolicy.allowTs,
              Boolean(v.audioUrl)
            );
            const rowExtension = mediaPolicyApi.containerExtension(rowFormat).replace(/^\./, "");
            const details = [durStr, qual ? `quality ${qual}` : "", kbps, sizeStr].filter(Boolean).join(", ");
            const name = `${title} ${rowFormat} file ${typeTag}${details ? ", " + details : ""}`;
            const downloadFileName = safeFileName(`${title} - ${qual || "video"}${hasAudio ? "" : " (no audio)"}`, rowExtension);

            found.set(key, {
              ...base,
              url: v.url,
              key,
              targetVideo: videoEl,
              name,
              quality: qual,
              format: rowFormat,
              height: q,
              downloadFileName,
              size: sizeBytes,
              stream: "hls",
              kind: "video",
              mediaType: hasAudio ? "both" : "video",
              dashAudioId: v.audioUrl || "",
              isDrmProtected: Boolean(v.protected),
              autoCheck: index === 0
            });
          });
          continue;
        }
      }

      if (isMediaFragment(base.url)) continue;
      if (knownHlsSubUrls.has(base.url)) continue;
      try {
        if (knownHlsSubUrls.has(new URL(base.url).pathname)) continue;
      } catch (_) {}

      const ytInfo = getYoutubeInfo(base.url);
      const mKey = mediaKey(base.url, base.stream);
      if (found.has(mKey)) continue;

      const videoEl = findVideoForStream(base.url) || (isPlatformPermalink() ? pickActiveVideo() : null) || pickActiveVideo() || document.querySelector("video");
      const title = getMediaTitle(videoEl);
      let name = "";
      let downloadFileName = "";

      const sizeVal = (base.size && base.size > 0) ? base.size : getYoutubeSize(base.url);
      base.size = sizeVal;

      let mediaType = "video";
      let typeTag = "[Video]";
      if (ytInfo) {
        if (ytInfo.kind === "music") {
          mediaType = "audio";
          typeTag = "[Audio only]";
        } else if (["18", "22", "37", "38"].includes(ytInfo.itag || "")) {
          mediaType = "both";
          typeTag = "[Video + Audio]";
        } else {
          mediaType = "video";
          typeTag = "[Video (no audio)]";
        }
        const sizeStr = sizeVal > 0 ? formatBytes(sizeVal) : "";
        name = `${title} - ${ytInfo.quality} (${ytInfo.format}) ${typeTag}${sizeStr ? ", " + sizeStr : ""}`;
        downloadFileName = safeFileName(`${title} - ${ytInfo.quality}${mediaType === "video" ? " (no audio)" : ""}`, ytInfo.ext);

        found.set(mKey, {
          ...base,
          key: mKey,
          targetVideo: videoEl,
          name,
          quality: ytInfo.quality,
          format: ytInfo.format,
          downloadFileName,
          mediaType,
          autoCheck: true
        });
      } else {
        const urlExt = extOf(base.url);
        const isSub = base.kind === "sub" || SUB_EXT.has(urlExt);
        const isDoc = base.kind === "doc" || DOC_EXT.has(urlExt);
        const isArchive = base.kind === "archive" || ARCHIVE_EXT.has(urlExt);
        const isProgram = PROGRAM_EXT.has(urlExt);
        const isGenericFile = !isProgram && base.kind === "file";
        const isAudio = base.kind === "music" || base.kind === "audio" || AUDIO_EXT.has(urlExt);

        if (isSub) {
          mediaType = "sub";
          const subExt = urlExt || "srt";
          typeTag = subExt === "srt" ? "[Subtitle/SRT]" : "[Subtitle]";
        } else if (isDoc) {
          mediaType = "doc";
          typeTag = "[Document]";
        } else if (isArchive) {
          mediaType = "archive";
          typeTag = "[Archive]";
        } else if (isProgram) {
          mediaType = "file";
          typeTag = "[Program]";
        } else if (isGenericFile) {
          mediaType = "file";
          typeTag = "[File]";
        } else if (isAudio) {
          mediaType = "audio";
          typeTag = "[Audio only]";
        } else {
          mediaType = "both";
          typeTag = "[Video + Audio]";
        }

        const tgInfo = parseTelegramStreamInfo(base.url);
        const ext = urlExt || (isSub ? "srt" : isDoc ? "pdf" : isArchive ? "zip" : isProgram ? "exe" : isGenericFile ? "bin" : isAudio ? "mp3" : "mp4");
        const formatExt = ext.toUpperCase();
        const effectiveSize = sizeVal > 0 ? sizeVal : ((tgInfo && tgInfo.size > 0) ? tgInfo.size : 0);
        base.size = effectiveSize;
        const sizeStr = effectiveSize > 0 ? formatBytes(effectiveSize) : "";
        const tgTitle = tgInfo && tgInfo.fileName
          ? cleanTitle(tgInfo.fileName.replace(/\.[a-z0-9]{1,10}$/i, ""))
          : "";
        const itemTitle = tgTitle || ((isDoc || isArchive || isProgram || isGenericFile || isSub)
          ? (decodeURIComponent(base.url.split("/").pop()?.split(/[?#]/)[0] || "").replace(/\.[a-z0-9]+$/i, "") || title)
          : title);
        const rawName = raw && typeof raw.name === "string" ? raw.name : "";
        const audioKbpsMatch = isAudio ? rawName.match(/\b(\d+(?:\.\d+)?)\s*kbps\b/i) : null;
        const audioKbps = audioKbpsMatch ? `${audioKbpsMatch[1]} kbps` : "";
        const exactVideo = findVideoByExactSrc(base.url);
        const reportedHeight = exactVideo && exactVideo.videoHeight ? exactVideo.videoHeight : 0;
        const qualityLabel = isAudio
          ? (audioKbps || "Audio")
          : (mediaType === "both" && reportedHeight > 0 ? `${reportedHeight}p${reportedHeight >= 720 ? " HD" : ""}` : "");
        const qualityDetail = isAudio
          ? audioKbps
          : (qualityLabel ? `quality ${qualityLabel}` : "");
        const details = [qualityDetail, sizeStr].filter(Boolean).join(", ");
        name = `${itemTitle} ${formatExt} file ${typeTag}${details ? ", " + details : ""}`;
        downloadFileName = safeFileName(itemTitle, ext);

        found.set(mKey, {
          ...base,
          key: mKey,
          targetVideo: videoEl,
          name,
          quality: qualityLabel,
          height: mediaType === "both" ? (reportedHeight || 0) : 0,
          format: formatExt,
          downloadFileName,
          mediaType,
          autoCheck: !isSub && !isDoc && !isArchive && !isProgram && !isGenericFile
        });
      }
    }

    // Direct video element check (if not yet found from network)
    if (!found.size) {
      const allVideos = Array.from(document.querySelectorAll("video")).filter((v) => {
        if (isSearchEngine() && v.paused && v.currentTime === 0 && (!hoveredVideo || v !== hoveredVideo)) return false;
        const r = v.getBoundingClientRect();
        return (r.width >= 160 && r.height >= 90) || !v.paused || v.duration > 0;
      });
      if (allVideos.length) {
        const v = allVideos.find((el) => !el.paused) || allVideos[0];
        const directSrc = (v.currentSrc && /^https?:/i.test(v.currentSrc)) ? v.currentSrc
          : (v.src && /^https?:/i.test(v.src)) ? v.src
          : null;
        if (directSrc) {
          const tgInfo = parseTelegramStreamInfo(directSrc);
          const title = getMediaTitle(v);
          const ext = extOf(directSrc) || "mp4";
          const dur = formatSecondsDuration(v.duration);
          const height = v.videoHeight || 720;
          const qual = height > 0 ? `quality ${height}p${height >= 720 ? " HD" : ""}` : "";
          const sizeVal = (tgInfo && tgInfo.size > 0) ? tgInfo.size : 0;
          const sizeStr = sizeVal > 0 ? formatBytes(sizeVal) : "";
          const details = [dur, qual, sizeStr].filter(Boolean).join(", ");
          const name = `${title} ${ext.toUpperCase()} file [Video + Audio]${details ? ", " + details : ""}`;
          const directKey = mediaKey(directSrc, "");
          found.set(directKey, {
            url: directSrc,
            kind: "video",
            mediaType: "both",
            stream: "",
            name,
            size: sizeVal,
            quality: height > 0 ? `${height}p${height >= 720 ? " HD" : ""}` : "",
            format: ext.toUpperCase(),
            downloadFileName: safeFileName(`${title}${qual ? " - " + qual : ""}`, ext),
            key: directKey,
            autoCheck: true
          });
        }
      }
    }

    const result = [...found.values()].sort((a, b) => {
      // DRM streams go to bottom
      if (Boolean(a.isDrmProtected) !== Boolean(b.isDrmProtected)) return a.isDrmProtected ? 1 : -1;

      // Group ordering: Videos (0) > Audio (1) > Subtitles (2) > Other Files (3)
      const rank = (it) => {
        if (it.mediaType === "both" || (it.kind === "video" && it.mediaType !== "audio")) return 0;
        if (it.mediaType === "audio" || it.kind === "music" || it.kind === "audio") return 1;
        if (it.mediaType === "sub" || it.kind === "sub") return 2;
        return 3;
      };
      const rankA = rank(a);
      const rankB = rank(b);
      if (rankA !== rankB) return rankA - rankB;

      // Sort by size descending if available
      const aSize = a.size || 0;
      const bSize = b.size || 0;
      if (aSize !== bSize) return bSize - aSize;
      return 0;
    });

    return result;
  }

  function setHostStyle(el, cssText) {
    try {
      if (el.style) {
        el.style.cssText = cssText;
      } else {
        el.setAttribute("style", cssText);
      }
    } catch (_) {}
  }

  const host = document.createElement("div");
  host.setAttribute("data-gannet-panel", "1");
  setHostStyle(host, "all: initial; display: block; position: fixed; top: 0; left: 0; width: 0; height: 0; z-index: 2147483647; pointer-events: none; transform: translate3d(0px, 0px, 0); will-change: transform;");
  let shadow = null;
  try {
    shadow = host.attachShadow({ mode: "open" });
  } catch (_) {}
  if (!shadow) return;

  let expanded = false;
  let dismissed = false;
  let toastMessage = "";
  let toastTimer = null;
  let helpOpen = false;
  let helpHost = null;
  let helpShadow = null;
  let customPosition = null;
  let isDragging = false;
  let hasDragged = false;
  let suppressClickUntil = 0;
  let triggerClickExpanded = null;
  let panelX = 0;
  let panelY = 0;
  let lastUrl = location.href;
  let lastVideoId = "";
  let candidates = [];
  let networkItems = [];
  let networkSignature = "";
  // Browser Integration policy: the shell publishes it on gannet-config, the
  // worker caches it under the 60 s capture-rules TTL and attaches it to every
  // gannet-streams reply. Defaults mirror the settings dialog.
  const mediaPolicyApi = typeof ReadmMediaPolicy !== "undefined" ? ReadmMediaPolicy : null;
  const mediaPolicy = { minSizeMb: 1, allowTs: true };
  const knownKeys = new Set();
  const dashManifests = new Map();
  const dashPending = new Set();
  const dashRetry = new Map();
  const hlsManifests = new Map();
  const hlsPending = new Set();
  const hlsRetry = new Map();

  // Pre-download size measurement. The manifest advertises peak bandwidth, which
  // can overstate a VBR stream by 2-3x; the native host measures the real
  // segment sizes. Results are keyed by manifest/variant and reused for the page.
  const MEASURE_CACHE_MS = 10 * 60 * 1000;
  const MEASURE_RETRY_MS = 60 * 1000;
  const MEASURE_MAX_ACTIVE = 2;
  const measuredSizes = new Map();
  const measureQueue = [];
  const measureQueued = new Set();
  const measurePending = new Set();
  const measureRetry = new Map();
  let measureActive = 0;
  let measureEpoch = 0;

  let hoveredVideo = null;
  let hoverHideTimer = null;
  let hoveringHost = false;
  let overNativeControls = false;
  let lastPointerAt = Date.now();
  let positionFrame = 0;
  let observedVideo = null;
  let lastRenderSignature = "";
  let otherExpanded = false;
  const collapsedGroups = new Set();
  let doneDownloadKey = "";
  let playbackHistoryVideo = null;
  let lastPlayingKey = "";
  const previousPlaybackKeys = new Set();
  const resizeObserver = typeof ResizeObserver === "function"
    ? new ResizeObserver(() => schedulePosition())
    : null;

  const CSS = `
    :host {
      all: initial;
      display: block;
      position: fixed;
      top: 0;
      left: 0;
      width: 0;
      height: 0;
      z-index: 2147483647;
      pointer-events: none;
    }

    .rea-root {
      all: initial;
      position: absolute;
      top: 0;
      left: 0;
      display: block;
      width: max-content;
      max-width: 100vw;
      color-scheme: dark;
      font-family: Inter, "Segoe UI Variable Text", system-ui, -apple-system, sans-serif;
      font-size: 12px;
      line-height: 1.2;
      -webkit-font-smoothing: antialiased;
      text-rendering: optimizeLegibility;
      pointer-events: none;
      opacity: 1;
      transition: opacity 160ms ease;
      will-change: opacity;
    }
    .rea-root.is-dim { opacity: 0.4; }
    .rea-root.is-dragging { cursor: grabbing !important; }
    .rea-root.is-dragging * { cursor: grabbing !important; }
    .rea-root.is-dragging .rea-pill,
    .rea-root.is-dragging .rea-popover {
      box-shadow: 0 8px 28px rgba(0, 0, 0, 0.5), 0 16px 48px rgba(0, 0, 0, 0.45);
    }
    .rea-root * { box-sizing: border-box; }

    .rea-pill {
      pointer-events: auto;
      display: inline-flex;
      align-items: stretch;
      height: 32px;
      border-radius: 10px;
      background: linear-gradient(180deg, rgba(48, 49, 53, 0.92), rgba(19, 19, 21, 0.88));
      border: 1px solid rgba(255, 255, 255, 0.24);
      box-shadow: 0 1px 0 rgba(255, 255, 255, 0.16) inset, 0 8px 26px rgba(0, 0, 0, 0.38);
      -webkit-backdrop-filter: blur(24px) saturate(155%);
      backdrop-filter: blur(24px) saturate(155%);
      overflow: hidden;
      user-select: none;
      -webkit-user-select: none;
      cursor: grab;
      touch-action: none;
      transition: border-color 160ms ease, box-shadow 180ms ease, background 180ms ease;
    }
    .rea-pill:hover { border-color: rgba(255, 255, 255, 0.38); box-shadow: 0 1px 0 rgba(255, 255, 255, 0.2) inset, 0 10px 30px rgba(0, 0, 0, 0.4); }

    .rea-trigger {
      display: inline-flex;
      align-items: center;
      height: 100%;
      margin: 0;
      padding: 0 10px;
      border: 0;
      background: transparent;
      color: #F3F4F6;
      font: inherit;
      cursor: pointer;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
      white-space: nowrap;
      transition: background 150ms ease, color 150ms ease, transform 150ms ease;
    }
    .rea-trigger:hover { background: rgba(255, 255, 255, 0.04); }
    .rea-trigger:active { background: rgba(255, 255, 255, 0.07); }
    .rea-trigger:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, 0.78); }

    .rea-badge {
      width: 18px;
      height: 18px;
      border-radius: 4px;
      background: linear-gradient(145deg, #9298A1, #555A62);
      display: inline-flex;
      align-items: center;
      justify-content: center;
      flex: 0 0 auto;
      margin-right: 8px;
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.18);
    }
    .rea-badge svg { display: block; width: 10px; height: 10px; }

    .rea-label {
      font-size: 12px;
      font-weight: 600;
      letter-spacing: -0.1px;
      color: #F3F4F6;
    }

    .rea-hint {
      display: inline-flex;
      align-items: center;
      gap: 3px;
      margin-left: 6px;
      padding: 2px 4px;
      border-radius: 4px;
      background: rgba(255, 255, 255, 0.035);
      color: #9CA3AF;
      font-family: "Cascadia Mono", "JetBrains Mono", ui-monospace, monospace;
      font-size: 11px;
      font-weight: 500;
      font-variant-numeric: tabular-nums;
      line-height: 1;
      white-space: nowrap;
    }
    .rea-chev { display: block; width: 7px; height: 7px; opacity: 0.8; transition: transform 180ms ease; }
    .rea-chevbtn {
      flex: 0 0 auto;
      width: 22px;
      height: 100%;
      margin: 0;
      padding: 0;
      border: 0;
      background: transparent;
      color: inherit;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      cursor: pointer;
      outline: none;
    }
    .rea-chevbtn:hover { background: rgba(255, 255, 255, .08); }
    .rea-chevbtn:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, .58); }
    .rea-pill.is-expanded .rea-chev { transform: rotate(180deg); }

    .rea-divider {
      width: 1px;
      flex: 0 0 auto;
      background: rgba(255, 255, 255, 0.08);
    }

    .rea-dismiss {
      width: 28px;
      height: 100%;
      margin: 0;
      padding: 0;
      border: 0;
      background: transparent;
      color: #9CA3AF;
      font-family: inherit;
      font-size: 15px;
      line-height: 1;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
    }
    .rea-dismiss:hover { color: #F3F4F6; background: rgba(255, 255, 255, 0.06); }
    .rea-dismiss:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, 0.78); }

    .rea-popover {
      pointer-events: auto;
      position: absolute;
      top: calc(100% + 4px);
      left: 0;
      width: min(380px, calc(100vw - 16px));
      max-height: min(320px, calc(100vh - 24px));
      display: flex;
      flex-direction: column;
      border-radius: 10px;
      background: linear-gradient(155deg, rgba(48, 49, 53, 0.94), rgba(18, 18, 20, 0.92));
      border: 1px solid rgba(255, 255, 255, 0.24);
      box-shadow: 0 1px 0 rgba(255, 255, 255, 0.18) inset, 0 10px 32px rgba(0, 0, 0, 0.38), 0 24px 60px rgba(0, 0, 0, 0.34);
      -webkit-backdrop-filter: blur(12px) saturate(140%);
      backdrop-filter: blur(12px) saturate(140%);
      overflow: hidden;
      transform-origin: top left;
      animation: rea-pop 190ms cubic-bezier(0.2, 0.85, 0.25, 1);
      z-index: 2;
    }
    .rea-popover.rea-up {
      top: auto;
      bottom: calc(100% + 4px);
      transform-origin: bottom left;
    }
    @keyframes rea-pop {
      from { opacity: 0; transform: scale(0.95); }
      to { opacity: 1; transform: scale(1); }
    }
    @keyframes rea-spin {
      from { transform: rotate(0deg); }
      to { transform: rotate(360deg); }
    }

    .rea-head {
      display: flex;
      align-items: center;
      gap: 8px;
      flex: 0 0 auto;
      min-width: 0;
      padding: 10px 12px;
      border-bottom: 1px solid rgba(255, 255, 255, 0.08);
      cursor: grab;
      touch-action: none;
      user-select: none;
      -webkit-user-select: none;
    }
    .rea-head-text {
      flex: 1 1 auto;
      min-width: 0;
      display: flex;
      flex-direction: column;
      gap: 2px;
    }
    .rea-title {
      min-width: 0;
      color: #F3F4F6;
      font-size: 13px;
      font-weight: 600;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .rea-subtitle {
      min-width: 0;
      color: #9CA3AF;
      font-size: 11px;
      font-weight: 400;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .rea-all {
      flex: 0 0 auto;
      height: 22px;
      margin: 0;
      padding: 0 8px;
      border: 1px solid rgba(255, 255, 255, 0.24);
      border-radius: 4px;
      background: linear-gradient(180deg, rgba(255, 255, 255, 0.22), rgba(255, 255, 255, 0.08));
      color: #F3F4F6;
      font-family: inherit;
      font-size: 11px;
      font-weight: 600;
      letter-spacing: -0.05px;
      line-height: 1;
      white-space: nowrap;
      cursor: pointer;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
      box-shadow: 0 1px 0 rgba(255, 255, 255, 0.16) inset;
      transition: background 160ms ease, border-color 160ms ease, transform 160ms ease, box-shadow 160ms ease;
    }
    .rea-all:hover { background: linear-gradient(180deg, rgba(255, 255, 255, 0.32), rgba(255, 255, 255, 0.14)); color: #FFFFFF; border-color: rgba(255, 255, 255, 0.42); transform: translateY(-1px); }
    .rea-all:active { transform: translateY(0); }
    .rea-all:focus-visible { box-shadow: 0 0 0 1px rgba(221, 225, 231, 0.82); }

    .rea-list {
      flex: 1 1 auto;
      min-height: 0;
      padding: 4px 0;
      overflow-y: auto;
      overscroll-behavior: contain;
      scrollbar-width: thin;
      scrollbar-color: rgba(255, 255, 255, 0.14) transparent;
    }
    .rea-list::-webkit-scrollbar { width: 6px; }
    .rea-list::-webkit-scrollbar-track { background: transparent; }
    .rea-list::-webkit-scrollbar-thumb { background: rgba(255, 255, 255, 0.14); border-radius: 3px; }
    .rea-list::-webkit-scrollbar-thumb:hover { background: rgba(255, 255, 255, 0.22); }

    .rea-group-btn {
      width: 100%;
      margin: 2px 0 0;
      padding: 6px 12px;
      border: 0;
      background: rgba(255, 255, 255, 0.03);
      color: #E5E7EB;
      font-family: inherit;
      font-size: 11.5px;
      font-weight: 600;
      display: flex;
      align-items: center;
      gap: 6px;
      text-align: left;
      cursor: pointer;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
      transition: background 120ms ease;
    }
    .rea-group-btn:hover { background: rgba(255, 255, 255, 0.07); }
    .rea-group-btn:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, 0.58); }
    .rea-group-name {
      flex: 1 1 auto;
      min-width: 0;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .rea-group-count {
      flex: 0 0 auto;
      padding: 1px 6px;
      border-radius: 999px;
      background: rgba(255, 255, 255, 0.08);
      color: #9CA3AF;
      font-size: 10px;
      font-weight: 600;
      font-variant-numeric: tabular-nums;
    }
    .rea-group-chev, .rea-other-chev {
      flex: 0 0 auto;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      color: #9CA3AF;
      transition: transform 140ms ease;
    }
    .rea-group-btn[aria-expanded="false"] .rea-group-chev { transform: rotate(-90deg); }
    .rea-other-toggle[aria-expanded="true"] .rea-other-chev { transform: rotate(90deg); }
    .rea-group-body.is-hidden, .rea-other-body.is-hidden { display: none; }

    .rea-section-title {
      padding: 6px 12px 3px;
      color: #9CA3AF;
      font-size: 10px;
      font-weight: 600;
      letter-spacing: 0.06em;
      text-transform: uppercase;
      line-height: 1.2;
    }

    .rea-other-toggle {
      width: 100%;
      margin: 2px 0 0;
      padding: 6px 12px;
      border: 0;
      background: transparent;
      color: #9CA3AF;
      font-family: inherit;
      font-size: 10.5px;
      font-weight: 600;
      letter-spacing: 0.04em;
      text-transform: uppercase;
      display: flex;
      align-items: center;
      gap: 6px;
      text-align: left;
      cursor: pointer;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
      transition: color 120ms ease, background 120ms ease;
    }
    .rea-other-toggle:hover { color: #E5E7EB; background: rgba(255, 255, 255, 0.05); }
    .rea-other-toggle:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, 0.58); }

    .rea-row {
      display: grid;
      grid-template-columns: 18px minmax(0, 1fr) auto;
      column-gap: 8px;
      align-items: center;
      padding: 8px 12px;
      border-radius: 6px;
      cursor: pointer;
      outline: none;
      transition: background 150ms ease;
    }
    .rea-row:hover, .rea-row:focus-visible { background: rgba(255, 255, 255, 0.08); }
    .rea-row:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, 0.58); }

    .rea-icon {
      grid-column: 1;
      display: flex;
      align-items: center;
      justify-content: center;
      width: 18px;
      height: 18px;
      color: #9CA3AF;
    }
    .rea-icon svg { display: block; width: 16px; height: 16px; }

    .rea-main {
      grid-column: 2;
      display: flex;
      flex-direction: column;
      gap: 3px;
      min-width: 0;
    }
    .rea-line1 {
      display: flex;
      align-items: center;
      gap: 6px;
      min-width: 0;
    }
    .rea-qtext {
      min-width: 0;
      color: #F3F4F6;
      font-size: 13px;
      font-weight: 600;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .rea-best {
      flex: 0 0 auto;
      padding: 1px 6px;
      border-radius: 999px;
      background: rgba(96, 165, 250, 0.18);
      border: 1px solid rgba(96, 165, 250, 0.42);
      color: #93C5FD;
      font-size: 10px;
      font-weight: 600;
      line-height: 1.3;
      white-space: nowrap;
    }
    .rea-state {
      flex: 0 0 auto;
      padding: 1px 6px;
      border-radius: 999px;
      font-size: 10px;
      font-weight: 600;
      line-height: 1.3;
      white-space: nowrap;
    }
    .rea-state.is-playing {
      background: rgba(34, 197, 94, 0.18);
      border: 1px solid rgba(34, 197, 94, 0.42);
      color: #86EFAC;
    }
    .rea-state.is-previous {
      background: rgba(156, 163, 175, 0.14);
      border: 1px solid rgba(156, 163, 175, 0.34);
      color: #D1D5DB;
    }

    .rea-meta {
      display: flex;
      align-items: center;
      gap: 5px;
      min-width: 0;
      color: #9CA3AF;
      font-size: 10.5px;
      line-height: 1;
      white-space: nowrap;
      overflow: hidden;
    }
    .rea-fmt {
      flex: 0 0 auto;
      color: #9CA3AF;
      font-family: "Cascadia Mono", "JetBrains Mono", ui-monospace, monospace;
      font-size: 10px;
      font-weight: 500;
      font-variant-numeric: tabular-nums;
    }

    .rea-mux, .rea-spec {
      flex: 0 0 auto;
      height: 19px;
      padding: 0 5px;
      display: inline-flex;
      align-items: center;
      border: 1px solid transparent;
      border-radius: 4px;
      font-size: 9.5px;
      font-weight: 500;
      line-height: 1;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .rea-mux.av {
      background: rgba(255, 255, 255, 0.07);
      border-color: rgba(255, 255, 255, 0.14);
      color: #D7DBE1;
    }
    .rea-mux.audio {
      background: rgba(255, 255, 255, 0.06);
      border-color: rgba(255, 255, 255, 0.13);
      color: #C3C8D0;
    }
    .rea-mux.neutral, .rea-spec {
      background: rgba(156, 163, 175, 0.08);
      border-color: rgba(156, 163, 175, 0.16);
      color: #9CA3AF;
    }

    .rea-tail {
      grid-column: 3;
      display: flex;
      align-items: center;
      justify-content: flex-end;
      color: #9CA3AF;
    }
    .rea-size {
      color: #F3F4F6;
      font-size: 12px;
      font-weight: 500;
      font-variant-numeric: tabular-nums;
      text-align: right;
      margin-right: 8px;
      white-space: nowrap;
    }
    .rea-dlbtn {
      flex: 0 0 auto;
      width: 28px;
      height: 28px;
      margin: 0;
      padding: 0;
      border: 0;
      border-radius: 6px;
      background: transparent;
      color: #9CA3AF;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      cursor: pointer;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
      transition: background 120ms ease, color 120ms ease;
    }
    .rea-dlbtn:hover, .rea-dlbtn:focus-visible { background: rgba(255, 255, 255, 0.1); color: #F3F4F6; }
    .rea-dlbtn:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, 0.78); }
    .rea-dlbtn.is-done { color: #4ADE80; }
    .rea-dlbtn.is-busy svg { animation: rea-spin 0.8s linear infinite; }
    .rea-dlbtn svg { display: block; width: 14px; height: 14px; }

    .rea-row.is-disabled { cursor: not-allowed; opacity: 0.55; }
    .rea-row.is-disabled:hover { background: transparent; }
    .rea-row.is-disabled .rea-qtext { color: #F87171; }
    .rea-row.is-disabled .rea-dlbtn { display: none; }

    .rea-foot {
      flex: 0 0 auto;
      display: flex;
      align-items: center;
      justify-content: flex-end;
      padding: 6px 12px;
      border-top: 1px solid rgba(255, 255, 255, 0.08);
    }
    .rea-foothelp {
      width: 24px;
      height: 24px;
      margin: 0;
      padding: 0;
      border: 0;
      border-radius: 5px;
      background: transparent;
      color: #9CA3AF;
      font-family: inherit;
      font-size: 12.5px;
      font-weight: 600;
      line-height: 1;
      cursor: pointer;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
      transition: color 120ms ease, background 120ms ease;
    }
    .rea-foothelp:hover { color: #F3F4F6; background: rgba(255, 255, 255, 0.06); }
    .rea-foothelp:active { background: rgba(255, 255, 255, 0.09); }
    .rea-foothelp:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, 0.78); }

    .rea-toast {
      pointer-events: none;
      width: max-content;
      max-width: min(320px, calc(100vw - 32px));
      margin-top: 8px;
      padding: 8px 12px;
      border: 1px solid rgba(255, 255, 255, 0.12);
      border-radius: 6px;
      background: linear-gradient(155deg, rgba(48, 49, 53, 0.96), rgba(18, 18, 20, 0.94));
      box-shadow: 0 1px 0 rgba(255, 255, 255, 0.14) inset, 0 8px 24px rgba(0, 0, 0, 0.36);
      -webkit-backdrop-filter: blur(20px) saturate(150%);
      backdrop-filter: blur(20px) saturate(150%);
      color: #F3F4F6;
      font-size: 11px;
      font-weight: 500;
      line-height: 1.35;
      animation: rea-pop 160ms cubic-bezier(0.2, 0.85, 0.25, 1);
      word-break: break-all;
      overflow-wrap: anywhere;
      box-sizing: border-box;
      white-space: normal;
      overflow: hidden;
    }
    .rea-toast.rea-toast-inline {
      width: auto;
      max-width: 100%;
      margin: 6px 6px 0;
      background: rgba(239, 68, 68, 0.08);
      border-color: rgba(239, 68, 68, 0.24);
      color: #FCA5A5;
      word-break: break-all;
      overflow-wrap: anywhere;
      box-sizing: border-box;
      white-space: normal;
      overflow: hidden;
    }

    @media (prefers-reduced-motion: reduce) {
      .rea-root, .rea-pill, .rea-trigger, .rea-chevbtn, .rea-chev, .rea-all, .rea-row, .rea-help-ok, .rea-dlbtn, .rea-foothelp, .rea-group-btn, .rea-other-toggle, .rea-group-chev, .rea-other-chev { transition: none; animation: none; }
      .rea-popover, .rea-toast, .rea-help-dialog, .rea-dlbtn.is-busy svg { animation: none; }
    }
  `;

  const HELP_CSS = `
    .rea-help-layer {
      position: fixed;
      inset: 0;
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 16px;
      pointer-events: auto;
      background: rgba(0, 0, 0, 0.45);
      -webkit-backdrop-filter: blur(2px);
      backdrop-filter: blur(2px);
      color-scheme: dark;
      font-family: Inter, "Segoe UI Variable Text", system-ui, -apple-system, sans-serif;
      font-size: 12px;
      line-height: 1.5;
      -webkit-font-smoothing: antialiased;
      text-rendering: optimizeLegibility;
    }
    .rea-help-layer * { box-sizing: border-box; }

    .rea-help-dialog {
      display: flex;
      flex-direction: column;
      width: min(360px, calc(100vw - 32px));
      max-height: calc(100vh - 32px);
      border-radius: 12px;
      background: linear-gradient(155deg, rgba(50, 51, 55, 0.96), rgba(19, 19, 21, 0.94));
      border: 1px solid rgba(255, 255, 255, 0.26);
      box-shadow: 0 1px 0 rgba(255, 255, 255, 0.18) inset, 0 12px 36px rgba(0, 0, 0, 0.4), 0 24px 64px rgba(0, 0, 0, 0.42);
      -webkit-backdrop-filter: blur(28px) saturate(160%);
      backdrop-filter: blur(28px) saturate(160%);
      overflow: hidden;
      animation: rea-help-in 210ms cubic-bezier(0.2, 0.85, 0.25, 1);
    }
    @keyframes rea-help-in {
      from { opacity: 0; transform: scale(0.96) translateY(2px); }
      to { opacity: 1; transform: none; }
    }

    .rea-help-head {
      display: flex;
      align-items: center;
      gap: 8px;
      flex: 0 0 auto;
      padding: 10px 10px 10px 14px;
      border-bottom: 1px solid rgba(255, 255, 255, 0.08);
      background: linear-gradient(90deg, rgba(255, 255, 255, 0.10), rgba(255, 255, 255, 0.025));
    }
    .rea-help-title {
      flex: 1 1 auto;
      min-width: 0;
      color: #F3F4F6;
      font-size: 12px;
      font-weight: 600;
      letter-spacing: -0.1px;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .rea-help-close {
      flex: 0 0 auto;
      width: 24px;
      height: 24px;
      margin: 0 -2px 0 0;
      padding: 0;
      border: 0;
      border-radius: 5px;
      background: transparent;
      color: #9CA3AF;
      font-family: inherit;
      font-size: 15px;
      line-height: 1;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
    }
    .rea-help-close:hover { color: #F3F4F6; background: rgba(255, 255, 255, 0.06); }
    .rea-help-close:focus-visible { box-shadow: inset 0 0 0 1px rgba(221, 225, 231, 0.78); }

    .rea-help-body {
      display: flex;
      gap: 12px;
      flex: 1 1 auto;
      min-height: 0;
      padding: 16px 14px;
      overflow-y: auto;
    }
    .rea-help-icon {
      flex: 0 0 auto;
      width: 30px;
      height: 30px;
      border-radius: 50%;
      background: linear-gradient(145deg, #9AA0A9, #565B64);
      color: #FFFFFF;
      display: flex;
      align-items: center;
      justify-content: center;
      box-shadow: 0 0 0 1px rgba(255, 255, 255, 0.28), inset 0 1px 0 rgba(255, 255, 255, 0.22);
    }
    .rea-help-icon svg { display: block; width: 16px; height: 16px; }
    .rea-help-copy {
      display: flex;
      flex-direction: column;
      gap: 10px;
      min-width: 0;
      color: #D1D5DB;
      font-size: 12px;
      line-height: 1.55;
    }
    .rea-help-copy p { margin: 0; }
    .rea-help-copy strong { color: #F3F4F6; font-weight: 600; }

    .rea-help-foot {
      display: flex;
      justify-content: flex-end;
      flex: 0 0 auto;
      padding: 10px 14px;
      border-top: 1px solid rgba(255, 255, 255, 0.08);
      background: linear-gradient(90deg, rgba(255, 255, 255, 0.02), rgba(255, 255, 255, 0.08));
    }
    .rea-help-ok {
      height: 28px;
      min-width: 64px;
      margin: 0;
      padding: 0 16px;
      border: 1px solid rgba(255, 255, 255, 0.34);
      border-radius: 7px;
      background: linear-gradient(180deg, #777D87, #41454C);
      color: #FFFFFF;
      font-family: inherit;
      font-size: 11.5px;
      font-weight: 600;
      line-height: 1;
      cursor: pointer;
      outline: none;
      -webkit-appearance: none;
      appearance: none;
      box-shadow: 0 4px 14px rgba(0, 0, 0, 0.32), inset 0 1px 0 rgba(255, 255, 255, 0.32);
      transition: background 160ms ease, border-color 160ms ease, transform 160ms ease, box-shadow 160ms ease;
    }
    .rea-help-ok:hover { background: linear-gradient(180deg, #9097A1, #565B64); border-color: rgba(255, 255, 255, 0.56); transform: translateY(-1px); }
    .rea-help-ok:active { background: linear-gradient(180deg, #626870, #3A3E45); border-color: rgba(255, 255, 255, 0.3); transform: translateY(0); }
    .rea-help-ok:focus-visible { box-shadow: 0 0 0 2px rgba(221, 225, 231, 0.55), inset 0 1px 0 rgba(255, 255, 255, 0.18); }

    @media (prefers-reduced-motion: reduce) {
      .rea-help-dialog { animation: none; }
    }
  `;

  function showToast(msg, duration = 2400) {
    toastMessage = msg;
    if (toastTimer) clearTimeout(toastTimer);
    render();
    toastTimer = setTimeout(() => {
      toastMessage = "";
      render();
    }, duration);
  }

  let contextInvalidated = false;

  function isContextInvalidated(err) {
    if (contextInvalidated) return true;
    try {
      if (typeof chrome === "undefined" || !chrome.runtime || !chrome.runtime.id) {
        contextInvalidated = true;
        return true;
      }
    } catch (_) {
      contextInvalidated = true;
      return true;
    }
    const msg = (err && (err.message || String(err))) || "";
    if (msg.toLowerCase().includes("context invalidated") || msg.toLowerCase().includes("context is invalidated")) {
      contextInvalidated = true;
      return true;
    }
    return false;
  }

  function triggerBrowserStream(item) {
    return new Promise((resolve) => {
      if (typeof window === "undefined" || typeof window.postMessage !== "function" || typeof window.addEventListener !== "function") {
        resolve({ ok: false, error: "Page bridge unavailable" });
        return;
      }
      const triggerId = "m_" + Math.random().toString(36).slice(2) + "_" + Date.now();
      let settled = false;
      const cleanup = () => {
        try { window.removeEventListener("message", onReply); } catch (_) {}
      };
      const timer = setTimeout(() => {
        if (settled) return;
        settled = true;
        cleanup();
        resolve({ ok: false, error: "Stream bridge timed out" });
      }, 8000);
      function onReply(event) {
        if (event.source !== window || !event.data || event.data.__gannetStreamCtrl !== "trigger-result") return;
        if (event.data.triggerId !== triggerId) return;
        if (settled) return;
        settled = true;
        clearTimeout(timer);
        cleanup();
        resolve({
          ok: !!event.data.ok,
          name: event.data.name || item.downloadFileName || item.name || "media",
          error: event.data.error || ""
        });
      }
      window.addEventListener("message", onReply);
      window.postMessage({
        __gannetStreamTrigger: {
          triggerId,
          url: item.url,
          name: item.downloadFileName || item.name || ""
        }
      }, "*");
    });
  }

  function sendItems(items) {
    if (!items || !items.length) return;
    if (isContextInvalidated()) {
      showToast("Gannet was updated. Please refresh this page (F5) to reconnect.");
      return;
    }

    const isWhatsApp = hostMatches(location.hostname, "whatsapp.com") || hostMatches(location.hostname, "whatsapp.net");
    const blobItems = [];
    const tgSwItems = [];
    const directItems = [];

    for (const it of items) {
      if (!it || !it.url) continue;
      if (it.url.startsWith("blob:") || isWhatsApp) {
        blobItems.push(it);
      } else if (isTelegramSwUrl(it.url)) {
        tgSwItems.push(it);
      } else {
        directItems.push(it);
      }
    }

    // In-memory decrypted blob (e.g. WhatsApp Web media): trigger browser download
    // so browser downloads the decrypted in-memory stream to disk, which Gannet stages and captures.
    if (blobItems.length) {
      for (const it of blobItems) {
        let blobUrl = it.url && it.url.startsWith("blob:") ? it.url : "";
        if (!blobUrl && isWhatsApp) {
          const v = it.targetVideo || hoveredVideo || pickActiveVideo() || document.querySelector("video");
          if (v && (v.currentSrc || v.src)) {
            const s = v.currentSrc || v.src;
            if (s.startsWith("blob:")) blobUrl = s;
          }
        }
        if (blobUrl) {
          let baseName = (it.downloadFileName || it.name || "WhatsApp Video").replace(/\.enc$/i, "");
          if (!/\.[a-zA-Z0-9]{2,5}$/i.test(baseName)) baseName += ".mp4";
          const a = document.createElement("a");
          a.href = blobUrl;
          a.download = baseName;
          document.body.appendChild(a);
          a.click();
          document.body.removeChild(a);
          showToast(`Started download: ${baseName}`);
        }
      }
    }

    // Telegram Web Service Worker stream/progressive/download URLs cannot be fetched
    // directly by the desktop engine (Telegram returns 302). Stream via in-page SW fetch.
    if (tgSwItems.length) {
      void Promise.all(tgSwItems.map((it) => triggerBrowserStream(it))).then((results) => {
        const okItem = results.find((r) => r && r.ok);
        if (okItem) {
          showToast(`Started download: ${okItem.name || "media"}`);
        } else {
          const err = (results[0] && results[0].error) || "Could not capture Telegram stream";
          showToast("Gannet: " + err);
        }
      });
    }

    if (!directItems.length) return;

    const payload = {
      type: "gannet-media",
      items: directItems.map((item) => ({
        url: item.url,
        name: item.downloadFileName || item.name,
        kind: item.kind,
        mediaType: item.mediaType || "",
        stream: item.stream || "",
        dashVideoId: item.dashVideoId || "",
        dashAudioId: item.dashAudioId || item.audioUrl || "",
        dashTextId: item.dashTextId || "",
        referrer: location.href
      }))
    };
    try {
      chrome.runtime.sendMessage(payload, (resp) => {
        const lastErr = chrome.runtime.lastError;
        if (lastErr) {
          if (isContextInvalidated(lastErr)) {
            showToast("Gannet was updated. Please refresh this page (F5) to reconnect.");
            return;
          }
          showToast("Gannet: " + (lastErr.message || "Native host not reachable"));
          return;
        }
        if (resp && resp.ok) {
          showToast(`Started download: ${directItems[0].downloadFileName || "media"}`);
        } else {
          showToast("Gannet: " + ((resp && resp.error) || "Triggering download..."));
        }
      });
    } catch (err) {
      if (isContextInvalidated(err)) {
        showToast("Gannet was updated. Please refresh this page (F5) to reconnect.");
        return;
      }
      showToast("Gannet: " + (err && err.message ? err.message : "send failed"));
    }
  }

  function probeDashManifests() {
    if (contextInvalidated || typeof chrome === "undefined" || !chrome.runtime || !chrome.runtime.sendMessage) return;
    for (const item of networkItems) {
      if (!item || item.stream !== "dash" || typeof item.url !== "string") continue;
      const url = item.url;
      if (dashManifests.has(url) || dashPending.has(url)) continue;
      if ((dashRetry.get(url) || 0) > Date.now()) continue;
      dashPending.add(url);
      try {
        chrome.runtime.sendMessage(
          { type: "gannet-dash-manifest", url, referrer: location.href },
          (resp) => {
            dashPending.delete(url);
            const runtimeError = chrome.runtime.lastError;
            if (runtimeError) {
              isContextInvalidated(runtimeError);
              dashRetry.set(url, Date.now() + 30000);
              return;
            }
            if (!resp || !resp.ok || typeof resp.text !== "string") {
              dashRetry.set(url, Date.now() + 30000);
              return;
            }
            const parsed = parseDashManifest(resp.text);
            if (!parsed) {
              dashRetry.set(url, Date.now() + 30000);
              return;
            }
            dashRetry.delete(url);
            dashManifests.set(url, parsed);
            scan();
          }
        );
      } catch (err) {
        isContextInvalidated(err);
        dashPending.delete(url);
        dashRetry.set(url, Date.now() + 30000);
      }
    }
  }

  function parseHlsMaster(text, baseUrl) {
    if (!text || !text.includes("#EXTM3U")) return null;
    const lines = text.split(/\r?\n/);
    const variants = [];
    const audioTracks = new Map();
    const subtitleTracks = [];
    let defaultAudioUrl = "";

    // 1. Extract audio & subtitle tracks from #EXT-X-MEDIA
    for (let i = 0; i < lines.length; i++) {
      const line = lines[i].trim();
      if (line.startsWith("#EXT-X-MEDIA:")) {
        const info = line.slice(13);
        const typeMatch = info.match(/TYPE=([A-Z0-9_-]+)/i);
        const mediaTypeStr = typeMatch ? typeMatch[1].toUpperCase() : "";
        if (mediaTypeStr === "AUDIO") {
          const groupMatch = info.match(/GROUP-ID="([^"]+)"/i) || info.match(/GROUP-ID=([A-Z0-9_-]+)/i);
          const uriMatch = info.match(/URI="([^"]+)"/i) || info.match(/URI=([^\s,]+)/i);
          const isDefault = /DEFAULT=YES/i.test(info) || /AUTOSELECT=YES/i.test(info);
          if (uriMatch) {
            try {
              const fullAudioUrl = new URL(uriMatch[1], baseUrl).href;
              const groupId = groupMatch ? groupMatch[1] : "default";
              audioTracks.set(groupId, fullAudioUrl);
              if (isDefault || !defaultAudioUrl) {
                defaultAudioUrl = fullAudioUrl;
              }
            } catch (_) {}
          }
        } else if (mediaTypeStr === "SUBTITLES") {
          const nameMatch = info.match(/NAME="([^"]+)"/i);
          const langMatch = info.match(/LANGUAGE="([^"]+)"/i);
          const uriMatch = info.match(/URI="([^"]+)"/i) || info.match(/URI=([^\s,]+)/i);
          if (uriMatch) {
            try {
              const fullSubUrl = new URL(uriMatch[1], baseUrl).href;
              const subName = (nameMatch && nameMatch[1]) || (langMatch && langMatch[1]) || "Subtitles";
              subtitleTracks.push({
                url: fullSubUrl,
                name: subName
              });
            } catch (_) {}
          }
        }
      }
    }

    // 2. Parse video variants from #EXT-X-STREAM-INF:
    let currentInf = null;
    for (let i = 0; i < lines.length; i++) {
      const line = lines[i].trim();
      if (!line) continue;
      if (line.startsWith("#EXT-X-STREAM-INF:")) {
        const info = line.slice(18);
        const bwMatch = info.match(/BANDWIDTH=(\d+)/i);
        const resMatch = info.match(/RESOLUTION=(\d+)x(\d+)/i);
        const codecsMatch = info.match(/CODECS="([^"]+)"/i);
        const audioGroupMatch = info.match(/AUDIO="([^"]+)"/i) || info.match(/AUDIO=([A-Z0-9_-]+)/i);
        const w = resMatch ? parseInt(resMatch[1], 10) : 0;
        const h = resMatch ? parseInt(resMatch[2], 10) : 0;
        const audioGroup = audioGroupMatch ? audioGroupMatch[1] : "";
        const matchingAudio = (audioGroup && audioTracks.get(audioGroup)) || defaultAudioUrl || "";
        currentInf = {
          bandwidth: bwMatch ? parseInt(bwMatch[1], 10) : 0,
          width: w,
          height: h,
          qualityP: Math.min(w, h) || h || w || 0,
          codecs: codecsMatch ? codecsMatch[1] : "",
          audioUrl: matchingAudio,
          protected: text.includes("#EXT-X-KEY:METHOD=SAMPLE-AES") || text.includes("KEYFORMAT=\"com.widevine\"")
        };
      } else if (!line.startsWith("#") && currentInf) {
        try {
          const streamUrl = new URL(line, baseUrl).href;
          variants.push({
            ...currentInf,
            url: streamUrl,
            masterUrl: baseUrl
          });
        } catch (_) {}
        currentInf = null;
      }
    }

    if (!variants.length && text.includes("#EXTINF:")) {
      let totalDuration = 0;
      const infRegex = /#EXTINF:([0-9.]+)/g;
      let match;
      while ((match = infRegex.exec(text)) !== null) {
        totalDuration += parseFloat(match[1]);
      }
      variants.push({
        bandwidth: 0,
        width: 0,
        height: 0,
        qualityP: 0,
        duration: Math.round(totalDuration),
        url: baseUrl,
        audioUrl: defaultAudioUrl || "",
        protected: text.includes("#EXT-X-KEY:METHOD=SAMPLE-AES") || text.includes("KEYFORMAT=\"com.widevine\"")
      });
      return variants;
    }

    // 3. Expose audio-only track if available
    for (const [_, aUrl] of audioTracks.entries()) {
      variants.push({
        bandwidth: 128000,
        width: 0,
        height: 0,
        qualityP: 0,
        codecs: "mp4a",
        url: aUrl,
        audioUrl: aUrl,
        isAudioOnly: true,
        protected: false
      });
      break; // Single best audio track option is enough
    }

    // 4. Expose subtitle tracks if available
    for (const sub of subtitleTracks) {
      variants.push({
        bandwidth: 0,
        width: 0,
        height: 0,
        qualityP: 0,
        url: sub.url,
        subName: sub.name,
        isSubtitle: true,
        protected: false
      });
    }

    variants.sort((a, b) => {
      if (a.isSubtitle && !b.isSubtitle) return 1;
      if (!a.isSubtitle && b.isSubtitle) return -1;
      if (a.isAudioOnly && !b.isAudioOnly) return 1;
      if (!a.isAudioOnly && b.isAudioOnly) return -1;
      return (b.qualityP || 0) - (a.qualityP || 0) || (b.bandwidth || 0) - (a.bandwidth || 0);
    });
    return variants.length ? variants : null;
  }

  function probeHlsManifests() {
    if (contextInvalidated || typeof chrome === "undefined" || !chrome.runtime || !chrome.runtime.sendMessage) return;
    for (const item of networkItems) {
      if (!item || item.stream !== "hls" || typeof item.url !== "string") continue;
      const url = item.url;
      if (hlsManifests.has(url) || hlsPending.has(url)) continue;
      if ((hlsRetry.get(url) || 0) > Date.now()) continue;
      hlsPending.add(url);
      try {
        chrome.runtime.sendMessage(
          { type: "gannet-hls-manifest", url, referrer: location.href },
          (resp) => {
            hlsPending.delete(url);
            const runtimeError = chrome.runtime.lastError;
            if (runtimeError) {
              isContextInvalidated(runtimeError);
              hlsRetry.set(url, Date.now() + 30000);
              return;
            }
            if (!resp || !resp.ok || typeof resp.text !== "string") {
              hlsRetry.set(url, Date.now() + 30000);
              return;
            }
            const parsed = parseHlsMaster(resp.text, url);
            if (!parsed) {
              hlsManifests.set(url, []);
              hlsRetry.set(url, Date.now() + 60000);
              return;
            }
            hlsRetry.delete(url);
            hlsManifests.set(url, parsed);
            scan();
          }
        );
      } catch (err) {
        isContextInvalidated(err);
        hlsPending.delete(url);
        hlsRetry.set(url, Date.now() + 30000);
      }
    }
  }

  function measureKey(url, videoId, audioId) {
    return `${url || ""}\n${videoId || ""}\n${audioId || ""}`;
  }

  function measuredSize(key) {
    const hit = measuredSizes.get(key);
    if (!hit) return null;
    if (Date.now() - hit.at > MEASURE_CACHE_MS) {
      measuredSizes.delete(key);
      return null;
    }
    return hit;
  }

  function measureBusy(key) {
    return measureQueued.has(key) || measurePending.has(key);
  }

  function measureBlocked(key) {
    return (measureRetry.get(key) || 0) > Date.now();
  }

  // Longest DASH manifest wins the default selection: ad-break manifests (a 35 s
  // spot playing over the same <video>) must never be what "Download all" grabs.
  function longestDashManifestUrl() {
    let bestUrl = "";
    let bestDuration = 0;
    for (const [url, manifest] of dashManifests.entries()) {
      if (!manifest || !(manifest.durationSec > 0)) continue;
      if (!networkItems.some((item) => item && item.url === url && item.stream === "dash")) continue;
      if (manifest.durationSec > bestDuration) {
        bestDuration = manifest.durationSec;
        bestUrl = url;
      }
    }
    return bestUrl;
  }

  // One measurement per manifest: the top clear video track. Lower variants are
  // derived by bandwidth ratio, so a page with 12 variants costs one probe.
  function requestMeasurements() {
    if (contextInvalidated || typeof chrome === "undefined" || !chrome.runtime || !chrome.runtime.sendMessage) return;
    const referrer = location.href;
    for (const [url, manifest] of dashManifests.entries()) {
      if (!manifest || !Array.isArray(manifest.videos) || !manifest.videos.length) continue;
      const clear = manifest.videos.filter((rep) => !rep.protected);
      if (!clear.length) continue;
      const top = clear[clear.length - 1];
      if (!top || !top.id) continue;
      const audioId = manifest.audio ? manifest.audio.id : "";
      enqueueMeasure({ url, stream: "dash", dashVideoId: top.id, dashAudioId: audioId, referrer });
    }
    const knownHlsUrls = new Set();
    for (const [, variants] of hlsManifests.entries()) {
      if (!Array.isArray(variants) || !variants.length) continue;
      for (const v of variants) {
        if (v && v.url) knownHlsUrls.add(v.url);
        if (v && v.audioUrl) knownHlsUrls.add(v.audioUrl);
      }
      const top = variants.find((v) => v && v.url && !v.isSubtitle && !v.isAudioOnly);
      if (!top) continue;
      enqueueMeasure({ url: top.url, stream: "hls", dashVideoId: "", dashAudioId: top.audioUrl || "", referrer });
    }
    for (const item of networkItems) {
      if (!item || item.stream !== "hls" || typeof item.url !== "string") continue;
      const url = item.url;
      if (hlsManifests.has(url) || knownHlsUrls.has(url) || isHlsAudioTrackUrl(url)) continue;
      enqueueMeasure({ url, stream: "hls", dashVideoId: "", dashAudioId: "", referrer });
    }
  }

  function enqueueMeasure(req) {
    const key = measureKey(req.url, req.dashVideoId, req.dashAudioId);
    req.key = key;
    if (measuredSize(key) || measureBusy(key) || measureBlocked(key)) return;
    measureQueued.add(key);
    measureQueue.push(req);
    pumpMeasure();
  }

  function pumpMeasure() {
    if (contextInvalidated || typeof chrome === "undefined" || !chrome.runtime || !chrome.runtime.sendMessage) {
      measureQueue.length = 0;
      measureQueued.clear();
      return;
    }
    while (measureActive < MEASURE_MAX_ACTIVE && measureQueue.length) {
      const req = measureQueue.shift();
      if (!req) break;
      measureQueued.delete(req.key);
      if (measuredSize(req.key) || measurePending.has(req.key)) continue;
      const epoch = measureEpoch;
      measurePending.add(req.key);
      measureActive++;
      let sent = true;
      try {
        chrome.runtime.sendMessage(
          {
            type: "gannet-measure-media",
            url: req.url,
            stream: req.stream,
            dashVideoId: req.dashVideoId,
            dashAudioId: req.dashAudioId,
            referrer: req.referrer
          },
          (resp) => {
            measureActive = Math.max(0, measureActive - 1);
            measurePending.delete(req.key);
            const runtimeError = chrome.runtime.lastError;
            if (runtimeError) isContextInvalidated(runtimeError);
            if (epoch === measureEpoch) {
              if (resp && resp.ok && Number(resp.totalBytes) > 0) {
                measureRetry.delete(req.key);
                measuredSizes.set(req.key, {
                  at: Date.now(),
                  bytes: Math.round(Number(resp.totalBytes)),
                  quality: typeof resp.quality === "string" ? resp.quality : "",
                  durationSec: Number(resp.durationSec) > 0 ? Number(resp.durationSec) : 0,
                  container: typeof resp.container === "string" ? resp.container.trim().toLowerCase() : ""
                });
                while (measuredSizes.size > 48) measuredSizes.delete(measuredSizes.keys().next().value);
                scan();
              } else {
                // Re-render so the row stops saying "size measuring…" and simply
                // omits the size until the retry window opens.
                measureRetry.set(req.key, Date.now() + MEASURE_RETRY_MS);
                scan();
              }
            }
            pumpMeasure();
          }
        );
      } catch (err) {
        sent = false;
        isContextInvalidated(err);
      }
      if (!sent) {
        measureActive = Math.max(0, measureActive - 1);
        measurePending.delete(req.key);
        measureRetry.set(req.key, Date.now() + MEASURE_RETRY_MS);
        scan();
      }
    }
  }

  function refreshStreams() {
    if (contextInvalidated || typeof chrome === "undefined" || !chrome.runtime || !chrome.runtime.sendMessage) return;
    try {
      chrome.runtime.sendMessage({ type: "gannet-streams" }, (resp) => {
        const runtimeError = chrome.runtime.lastError;
        if (runtimeError) {
          isContextInvalidated(runtimeError);
          return;
        }
        if (!resp || !Array.isArray(resp.items)) return;
        applyMediaPolicy(resp);
        const signature = resp.items.map((item) => item.url).join("\n");
        networkSignature = signature;
        networkItems = resp.items;
        scan();
        probeDashManifests();
        probeHlsManifests();
      });
    } catch (err) {
      isContextInvalidated(err);
    }
  }

  function clearStreams() {
    networkItems = [];
    networkSignature = "";
    dashManifests.clear();
    dashPending.clear();
    dashRetry.clear();
    hlsManifests.clear();
    hlsPending.clear();
    hlsRetry.clear();
    // Navigating away invalidates in-flight probes: bump the epoch so late
    // replies land in a dead generation instead of polluting the new page.
    measureEpoch++;
    measureQueue.length = 0;
    measureQueued.clear();
    measurePending.clear();
    measuredSizes.clear();
    measureRetry.clear();
    measureActive = 0;
    knownKeys.clear();
    playbackHistoryVideo = null;
    lastPlayingKey = "";
    previousPlaybackKeys.clear();
    if (typeof chrome === "undefined" || !chrome.runtime || !chrome.runtime.sendMessage) return;
    try {
      chrome.runtime.sendMessage({ type: "gannet-streams-clear" }, () => {});
    } catch (_) {
      /* ignore */
    }
  }

  const NATIVE_CONTROL_SELECTOR = [
    ".ytp-chrome-bottom",
    ".ytp-chrome-top",
    ".ytp-chrome-controls",
    ".ytp-gradient-bottom",
    ".ytp-gradient-top",
    ".vp-controls",
    ".vjs-control-bar",
    ".plyr__controls",
    ".jw-controls",
    ".shaka-controls-container"
  ].join(",");

  function isNativeControlsTarget(target) {
    if (!target || typeof target.closest !== "function") return false;
    try {
      return Boolean(target.closest(NATIVE_CONTROL_SELECTOR));
    } catch (_) {
      return false;
    }
  }

  const PLAYER_CONTAINER_SELECTOR = "#movie_player, .html5-video-player, ytd-player, ytd-reel-video-renderer";

  function playerContainerFor(video) {
    if (!video || !video.closest) return null;
    const container = video.closest(PLAYER_CONTAINER_SELECTOR);
    if (!container) return null;
    const rect = container.getBoundingClientRect();
    if (rect.width < 80 || rect.height < 45) return null;
    return container;
  }

  function anchorRectFor(video) {
    const container = playerContainerFor(video);
    let rect = null;
    if (container) {
      const containerRect = container.getBoundingClientRect();
      // YouTube parks the <video> outside a zero-height wrapper (e.g.
      // `top: -495px`), so the player container is what the viewer sees.
      if (containerRect.bottom > 0 && containerRect.top < window.innerHeight
        && containerRect.right > 0 && containerRect.left < window.innerWidth) {
        rect = containerRect;
      }
    }
    if (!rect) rect = video.getBoundingClientRect();
    const offset = frameOffsetFor(video);
    if (!offset.dx && !offset.dy) return rect;
    const width = safeNumber(rect.width);
    const height = safeNumber(rect.height);
    const left = safeNumber(rect.left) + offset.dx;
    const top = safeNumber(rect.top) + offset.dy;
    const right = (rect.right !== undefined && rect.right !== null ? safeNumber(rect.right) : safeNumber(rect.left) + width) + offset.dx;
    const bottom = (rect.bottom !== undefined && rect.bottom !== null ? safeNumber(rect.bottom) : safeNumber(rect.top) + height) + offset.dy;
    return { left, top, right, bottom, width, height };
  }

  function visibleRectFor(video) {
    const rect = anchorRectFor(video);
    const left = Math.max(rect.left, 0);
    const top = Math.max(rect.top, 0);
    const right = Math.min(rect.right, window.innerWidth);
    const bottom = Math.min(rect.bottom, window.innerHeight);
    return {
      left,
      top,
      right,
      bottom,
      width: Math.max(0, right - left),
      height: Math.max(0, bottom - top)
    };
  }

  function pickActiveVideo() {
    const videos = Array.from(queryAllDeep("video")).filter((video) => {
      const visible = visibleRectFor(video);
      return visible.width >= 80 && visible.height >= 45;
    });
    if (!videos.length) return null;

    const isMainPlayer = (video) => Boolean(
      video.closest("#movie_player, .html5-video-player, ytd-player, ytd-reel-video-renderer")
    );
    const visibleArea = (video) => {
      const visible = visibleRectFor(video);
      return visible.width * visible.height;
    };
    const playing = videos
      .filter((video) => !video.paused && video.currentTime > 0)
      .sort((a, b) => visibleArea(b) - visibleArea(a));
    const mainPlaying = playing.find(isMainPlayer);
    const mainVisible = videos
      .filter(isMainPlayer)
      .sort((a, b) => visibleArea(b) - visibleArea(a))[0];

    if (isPlatformPermalink()) {
      return mainPlaying || playing[0] || mainVisible || videos[0] || null;
    }
    return mainPlaying || playing[0]
      || (hoveredVideo && videos.includes(hoveredVideo) ? hoveredVideo : null);
  }

  function qualityRank(label) {
    const text = String(label || "");
    const resolution = text.match(/(\d{3,4})p/i);
    if (resolution) return Number(resolution[1]);
    const rate = text.match(/(\d+(?:\.\d+)?)\s*kbps/i);
    if (rate) return Number(rate[1]) / 1000;
    return 0;
  }

  function deriveUrlQuality(url) {
    if (!url || typeof url !== "string") return "";
    let pathname = "";
    try {
      pathname = new URL(url, "https://example.invalid").pathname;
    } catch (_) {
      pathname = url.split(/[?#]/)[0];
    }
    if (!pathname) return "";
    const segments = pathname.split("/").filter(Boolean);
    // Conservative URL quality fallback:
    // 1. Prefer bounded WxH dimension pair (min dimension 144..4320, max <= 7680).
    for (const rawSeg of segments) {
      let seg = rawSeg;
      try { seg = decodeURIComponent(rawSeg); } catch (_) {}
      const dim = seg.match(/(?:^|[\s._-])(\d{3,4})x(\d{3,4})(?:[\s._-]|$)/i);
      if (dim) {
        const w = Number(dim[1]);
        const h = Number(dim[2]);
        const q = Math.min(w, h);
        const maxDim = Math.max(w, h);
        if (q >= 144 && q <= 4320 && maxDim <= 7680) {
          return `${q}p${q >= 720 ? " HD" : ""}`;
        }
      }
    }
    // 2. Single-number rendition token (e.g. 720p, 1080p60):
    //    require 144..4320, token boundaries, and segment stem containing p, x, or quality.
    for (const rawSeg of segments) {
      let seg = rawSeg;
      try { seg = decodeURIComponent(rawSeg); } catch (_) {}
      const stem = seg.replace(/\.[a-z0-9]{1,8}$/i, "");
      if (!/(?:p|x|quality)/i.test(stem)) continue;
      const tok = stem.match(/(?:^|[\s._-])(\d{3,4})p(?:\d{2,4})?(?:[\s._-]|$)/i);
      if (tok) {
        const n = Number(tok[1]);
        if (n >= 144 && n <= 4320) {
          return `${n}p`;
        }
      }
    }
    return "";
  }

  function deriveQuality(item) {
    const explicit = item && item.quality ? String(item.quality).trim().replace(/^quality\s+/i, "").trim() : "";
    if (explicit && !/^(?:stream|file|video|audio|subtitles?)$/i.test(explicit)) return explicit;
    const name = String((item && item.name) || "");
    const resolution = name.match(/\b(\d{3,4}p(?:\s*(?:HD|4K|2K|8K))?)\b/i);
    if (resolution) return resolution[1].replace(/\s+/g, " ");
    const rate = name.match(/\b(\d+(?:\.\d+)?\s*kbps)\b/i);
    if (rate) return rate[1];
    if (!item) return "Stream";
    const isNonVideoType = item.mediaType === "sub" || item.kind === "sub"
      || item.mediaType === "audio" || item.kind === "music" || item.kind === "audio"
      || item.isDrmProtected
      || item.mediaType === "doc" || item.kind === "doc"
      || item.kind === "archive" || item.kind === "file";
    if (!isNonVideoType) {
      const urlQuality = deriveUrlQuality(item.url);
      if (urlQuality) return urlQuality;
    }
    if (item.mediaType === "sub" || item.kind === "sub") return "Subtitles";
    if (item.mediaType === "audio" || item.kind === "music") return "Audio";
    if (item.isDrmProtected) return "DRM";
    if (item.kind === "doc") return "Document";
    if (item.kind === "archive") return "Archive";
    if (item.kind === "file") return "File";
    return "Stream";
  }

  function bestQuality(items) {
    let best = "";
    let bestRank = -1;
    for (const item of (Array.isArray(items) ? items : [])) {
      if (!item) continue;
      if (item.mediaType === "sub" || item.kind === "sub"
        || item.mediaType === "doc" || item.kind === "doc"
        || item.kind === "archive" || item.kind === "file") continue;
      const quality = deriveQuality(item);
      const rank = qualityRank(quality);
      if (rank > bestRank || (rank === bestRank && !best)) {
        bestRank = rank;
        best = quality;
      }
    }
    return best;
  }

  function qualityHint(items) {
    const best = bestQuality(items);
    if (!best) return "Streams";
    return best.replace(/\s+(?:HD|4K|2K|8K)$/i, "");
  }

  function itemFormat(item) {
    if (item && item.format) return String(item.format).toUpperCase();
    const ext = extOf((item && (item.url || item.downloadFileName)) || "");
    if (ext) return ext.toUpperCase();
    const match = String((item && item.name) || "").match(/\b(MP4|WEBM|MKV|M4A|MP3|SRT|VTT|PDF|ZIP|EXE)\b/i);
    return match ? match[1].toUpperCase() : "FILE";
  }

  function itemTitleText(item) {
    const name = String((item && item.name) || "").trim();
    if (!name) return overlayTitle();
    const quality = String((item && item.quality) || "").trim();
    if (quality) {
      const escaped = quality.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
      const match = name.match(new RegExp(`^(.*?)\\s+-\\s+${escaped}\\s*(?:\\([^)]*\\))?\\s*\\[[^\\]]*\\]`, "i"));
      if (match && match[1]) return match[1].trim();
    }
    const patterns = [
      /^(.*?)\s+-\s+.*?\[[^\]]*(?:Subtitle|Audio only)[^\]]*\]/i,
      /^(.*?)\s+(?:MP4|M4A|MP3|WEBM|MKV|MOV|FLV|TS|TTML|VTT|SRT|ASS|DFXP|LRC|PDF|ZIP|EXE|FILE)\s+(?:file\s+)?\[/i,
      /^(.*?)\s*\(Protected DRM Stream\)/i
    ];
    const format = String((item && item.format) || "").trim();
    if (format) {
      const escapedFormat = format.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
      patterns.unshift(new RegExp(`^(.*?)\\s+${escapedFormat}\\s+file\\b`, "i"));
    }
    for (const pattern of patterns) {
      const match = name.match(pattern);
      if (match && match[1]) return match[1].replace(/^🔒\s*/, "").trim();
    }
    return name.replace(/^🔒\s*/, "").trim() || overlayTitle();
  }

  function itemDetails(item) {
    const format = `${itemFormat(item)} file`;
    const badge = itemBadge(item);
    const quality = deriveQuality(item);
    if (item && item.isDrmProtected) return { format, qualifier: "DRM protected" };
    if (badge.label === "Subtitle") {
      let language = quality && !/^subtitles?$/i.test(quality) ? quality : "";
      if (!language) {
        const match = String((item && item.name) || "").match(/\s-\s([^\[]+?)\s*\[[^\]]*Subtitle[^\]]*\]/i);
        if (match) language = match[1].trim();
      }
      return { format, qualifier: language ? `${language} subtitles` : "subtitles" };
    }
    if (badge.label === "Audio Only") {
      const rate = quality && !/^(?:audio|stream|file)$/i.test(quality) ? quality : "";
      return { format, qualifier: rate ? `${rate} audio` : "audio" };
    }
    if (badge.label === "Document" || badge.label === "Archive" || badge.label === "File") {
      return { format, qualifier: "" };
    }
    const valid = quality && !/^(?:stream|file|drm)$/i.test(quality);
    return { format, qualifier: valid ? `quality ${quality}` : "" };
  }

  function itemBadge(item) {
    const name = String((item && item.name) || "");
    const kind = item && item.kind;
    const mediaType = item && item.mediaType;
    if (mediaType === "sub" || kind === "sub" || /\[(?:Subtitle|SRT|VTT)/i.test(name)) {
      return { label: "Subtitle", cls: "neutral" };
    }
    if (mediaType === "doc" || kind === "doc" || /\[Document\]/i.test(name)) {
      return { label: "Document", cls: "neutral" };
    }
    if (mediaType === "archive" || kind === "archive" || /\[Archive\]/i.test(name)) {
      return { label: "Archive", cls: "neutral" };
    }
    if (mediaType === "file" || kind === "file" || /\[(?:Program|File)\]/i.test(name)) {
      return { label: "File", cls: "neutral" };
    }
    if (mediaType === "audio" || kind === "music" || kind === "audio" || /\[Audio only\]/i.test(name)) {
      return { label: "Audio Only", cls: "audio" };
    }
    if (mediaType === "video" || /\[Video \(no audio\)\]/i.test(name)) {
      return { label: "Video", cls: "neutral" };
    }
    return { label: "Video + Audio", cls: "av" };
  }

  const USERNAME_POST_RE = /^.+\(@[^)]+\)\s+on\s+(X|Twitter|Instagram|Facebook)\b/i;
  const BARE_SITE_NAME_RE = /^(?:youtube(?:\s*music)?|x|twitter|instagram|facebook|tiktok|reddit|twitch|vimeo|netflix|bilibili|dailymotion|hotstar|threads|soundcloud|spotify|home|watch)$/i;
  const GENERIC_TITLE_RE = /^(?:video|file|stream|media|audio|download|player|watch|home|index|untitled)$/i;
  const OTHER_FORMAT_SET = new Set(["EXE", "HTML", "HTM", "JSON"]);
  const OTHER_EXT_SET = new Set(["exe", "html", "htm", "json"]);
  const SECTION_DEFS = [
    { id: "av", label: "VIDEO + AUDIO" },
    { id: "audio", label: "AUDIO ONLY" },
    { id: "video", label: "VIDEO ONLY" },
    { id: "subtitles", label: "SUBTITLES" },
    { id: "other", label: "OTHER FILES" }
  ];

  function isAudioOnlyItem(item) {
    if (!item) return false;
    const name = String(item.name || "");
    return item.mediaType === "audio" || item.kind === "music" || item.kind === "audio" || /\[Audio only\]/i.test(name);
  }

  function isRejectedMediaTitle(raw) {
    const t = decodeHtmlEntities(String(raw || "")).replace(/\s+/g, " ").trim();
    if (!t) return true;
    if (GENERIC_TITLE_RE.test(t)) return true;
    if (USERNAME_POST_RE.test(t)) return true;
    if (BARE_SITE_NAME_RE.test(t)) return true;
    try {
      const host = (typeof location !== "undefined" && location && location.hostname ? String(location.hostname) : "").toLowerCase();
      if (host) {
        const noWww = host.replace(/^www\./, "");
        const root = noWww.split(".")[0] || "";
        const lower = t.toLowerCase();
        if (lower === host || lower === noWww || (root && lower === root)) return true;
      }
    } catch (_) {}
    return false;
  }

  function extractUrlFilenameBase(rawUrl) {
    if (!rawUrl || typeof rawUrl !== "string") return "";
    if (/^(?:blob|data):/i.test(rawUrl)) return "";
    const tgInfo = parseTelegramStreamInfo(rawUrl);
    if (tgInfo && tgInfo.fileName) {
      return decodeHtmlEntities(tgInfo.fileName.replace(/\.[a-z0-9]{1,10}$/i, "")).trim();
    }
    try {
      const baseHref = (typeof location !== "undefined" && location && location.href) ? location.href : "https://example.com/";
      const pathname = new URL(rawUrl, baseHref).pathname || "";
      const seg = pathname.split("/").filter(Boolean).pop() || "";
      if (!seg) return "";
      const decoded = decodeURIComponent(seg);
      const ext = (decoded.match(/\.([a-z0-9]{1,10})$/i) || [])[1] || "";
      const stem = decoded.replace(/\.[a-z0-9]{1,10}$/i, "").trim();
      if (!stem) return "";
      if (/^(?:m3u8|mpd)$/i.test(ext) && /^(?:master|playlist|manifest|index)$/i.test(stem)) return "";
      return decodeHtmlEntities(stem);
    } catch (_) {
      return "";
    }
  }

  function resolveMediaDisplayName(item, videoEl) {
    const it = item && typeof item === "object" ? item : {};
    const candidatesList = [];

    // (a) item.downloadFileName base
    if (it.downloadFileName && typeof it.downloadFileName === "string") {
      let df = decodeHtmlEntities(it.downloadFileName).trim();
      df = (df.split(/[\\/]/).pop() || "").trim();
      df = df.replace(/\.[a-z0-9]{1,10}$/i, "").trim();
      df = df.replace(/\s*\(no audio\)\s*$/i, "").trim();
      if (it.quality && typeof it.quality === "string" && it.quality.trim()) {
        const escQ = it.quality.trim().replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
        df = df.replace(new RegExp(`\\s+-\\s+${escQ}\\s*$`, "i"), "").trim();
      }
      df = df.replace(/\s+-\s+(?:quality\s+)?(?:\d{3,4}p(?:\s*(?:HD|4K|2K|8K))?|\d+(?:\.\d+)?\s*kbps|Audio|video)\s*$/i, "").trim();
      if (df) candidatesList.push(df);
    }

    // (b) itemTitleText(item) when item has a name
    if (it.name && typeof it.name === "string" && it.name.trim()) {
      candidatesList.push(itemTitleText(it));
    }

    // (c) videoEl title / aria-label
    if (videoEl) {
      const attrTitle = typeof videoEl.getAttribute === "function"
        ? (videoEl.getAttribute("title") || videoEl.getAttribute("aria-label") || "")
        : (videoEl.title || videoEl.ariaLabel || "");
      if (attrTitle && String(attrTitle).trim()) {
        candidatesList.push(String(attrTitle).trim());
      }
      // (d) getMediaTitle(videoEl) when videoEl given
      const mediaTitle = getMediaTitle(videoEl);
      if (mediaTitle) candidatesList.push(mediaTitle);
    }

    // (e) currentSrc / src filename base from item.url (and videoEl fallback)
    const urlBase = extractUrlFilenameBase(it.url);
    if (urlBase) candidatesList.push(urlBase);
    if (videoEl) {
      const vSrc = videoEl.currentSrc || videoEl.src || "";
      const vBase = extractUrlFilenameBase(vSrc);
      if (vBase) candidatesList.push(vBase);
    }

    for (const candidate of candidatesList) {
      const cleaned = decodeHtmlEntities(String(candidate || "")).replace(/\s+/g, " ").trim();
      if (!isRejectedMediaTitle(cleaned)) return cleaned;
    }

    return isAudioOnlyItem(it) ? "Audio" : "Video";
  }

  function classifyStreamItem(item) {
    const it = item && typeof item === "object" ? item : {};
    const badge = itemBadge(it);
    const fmt = itemFormat(it).replace(/\s+file$/i, "").trim();
    const urlExt = extOf(it.url || "").toLowerCase();
    let isStatusEndpoint = false;
    if (it.url && !it.stream && !VIDEO_EXT.has(urlExt) && !AUDIO_EXT.has(urlExt) && !SUB_EXT.has(urlExt)) {
      try {
        const baseHref = (typeof location !== "undefined" && location && location.href) ? location.href : "https://example.com/";
        const pathname = new URL(it.url, baseHref).pathname || "";
        isStatusEndpoint = /\/status(?:\.[a-z0-9]+)?$/i.test(pathname);
      } catch (_) {}
    }

    if (badge.label === "Subtitle") {
      return { sectionId: "subtitles", iconKind: "subtitle", typeLabel: "Subtitle", typeCls: "neutral", formatLabel: fmt };
    }
    const isOther = badge.label === "Document"
      || badge.label === "Archive"
      || badge.label === "File"
      || OTHER_FORMAT_SET.has(fmt)
      || OTHER_EXT_SET.has(urlExt)
      || it.kind === "file" || it.kind === "doc" || it.kind === "archive"
      || isStatusEndpoint;
    if (isOther) {
      const typeLabel = (badge.label === "Document" || badge.label === "Archive" || badge.label === "File") ? badge.label : "File";
      return { sectionId: "other", iconKind: "other", typeLabel, typeCls: "neutral", formatLabel: fmt };
    }
    if (badge.label === "Audio Only") {
      return { sectionId: "audio", iconKind: "audio", typeLabel: "Audio Only", typeCls: "audio", formatLabel: fmt };
    }
    if (badge.label === "Video") {
      return { sectionId: "video", iconKind: "video", typeLabel: "Video Only", typeCls: "neutral", formatLabel: fmt };
    }
    if (it.isDrmProtected) {
      return { sectionId: "av", iconKind: "other", typeLabel: "DRM Protected", typeCls: "neutral", formatLabel: fmt };
    }
    return { sectionId: "av", iconKind: "av", typeLabel: "Video + Audio", typeCls: "av", formatLabel: fmt };
  }

  function mapCodecSpec(rawCodecs, sectionId) {
    const c = String(rawCodecs || "").toLowerCase();
    if (!c) return "";
    if (sectionId === "audio") {
      if (c.includes("opus")) return "Opus";
      if (c.includes("mp4a") || c.includes("aac")) return "AAC";
      return "";
    }
    if (c.includes("avc") || c.includes("h264") || c.includes("h.264")) return "H.264";
    if (c.includes("vp9") || c.includes("vp09")) return "VP9";
    if (c.includes("av01") || /\bav1\b/.test(c)) return "AV1";
    if (c.includes("opus")) return "Opus";
    if (c.includes("mp4a") || c.includes("aac")) return "AAC";
    return "";
  }

  const CONCRETE_QUALITY_RE = /\b(?:\d{3,4}p(?:\s*(?:HD|4K|2K|8K))?|\d+(?:\.\d+)?\s*kbps|HD|4K|2K|8K)\b/i;

  const NON_MEDIA_RESOURCE_EXT = new Set([
    "srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc",
    "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "rtf", "odt", "csv",
    "css", "js", "mjs", "html", "htm", "json", "xml", "svg", "ico", "woff", "woff2", "ttf", "otf"
  ]);

  function normalizePlaybackUrl(rawUrl) {
    if (!rawUrl || typeof rawUrl !== "string") return null;
    try {
      const baseHref = (typeof location !== "undefined" && location && location.href) ? location.href : "https://example.com/";
      const u = new URL(rawUrl, baseHref);
      if (!/^https?:$/i.test(u.protocol)) return null;
      const origin = u.origin.toLowerCase();
      const pathname = u.pathname || "/";
      const lastSlash = pathname.lastIndexOf("/");
      const dir = lastSlash >= 0 ? pathname.slice(0, lastSlash + 1) : "/";
      return {
        origin,
        pathname,
        originPath: `${origin}${pathname}`,
        dir
      };
    } catch (_) {
      return null;
    }
  }

  function resourceEntryTime(entry) {
    if (!entry || typeof entry !== "object") return -1;
    const responseEnd = Number(entry.responseEnd);
    if (Number.isFinite(responseEnd) && responseEnd > 0) return responseEnd;
    const startTime = Number(entry.startTime);
    const duration = Number(entry.duration);
    if (Number.isFinite(startTime) && startTime >= 0 && Number.isFinite(duration) && duration > 0) {
      return startTime + duration;
    }
    if (Number.isFinite(startTime) && startTime >= 0) return startTime;
    return -1;
  }

  function isMediaResourceEntry(rawUrl, initiator) {
    if (initiator === "video" || initiator === "audio") return true;
    if (isMediaFragment(rawUrl)) return true;
    const ext = extOf(rawUrl);
    if (SKIP_EXT.has(ext) || VIDEO_EXT.has(ext) || AUDIO_EXT.has(ext)) return true;
    if (ext && NON_MEDIA_RESOURCE_EXT.has(ext)) return false;
    if (initiator === "fetch" || initiator === "xmlhttprequest") return true;
    return false;
  }

  function isManifestCandidate(item) {
    if (!item || typeof item !== "object") return false;
    const stream = String(item.stream || "").toLowerCase();
    if (stream === "hls" || stream === "dash") return true;
    return SKIP_EXT.has(extOf(item.url || ""));
  }

  function isPlaybackTrackableItem(item) {
    if (!item || typeof item !== "object" || item.isDrmProtected) return false;
    if (!item.url || typeof item.url !== "string") return false;
    const cls = classifyStreamItem(item);
    return cls.sectionId === "av" || cls.sectionId === "video" || cls.sectionId === "audio";
  }

  function stateAriaSuffix(playbackState) {
    if (playbackState === "playing") return ", playing";
    if (playbackState === "previous") return ", previously played";
    return "";
  }

  function applyPlaybackStates(list, activeVideo) {
    const items = Array.isArray(list) ? list : [];
    if (activeVideo !== playbackHistoryVideo) {
      playbackHistoryVideo = activeVideo || null;
      lastPlayingKey = "";
      previousPlaybackKeys.clear();
    }
    if (!activeVideo || !items.length) {
      for (const item of items) {
        if (item && typeof item === "object") item.playbackState = "";
      }
      return;
    }

    const directOriginPaths = new Set();
    const addDirect = (rawUrl) => {
      const norm = normalizePlaybackUrl(rawUrl);
      if (norm) directOriginPaths.add(norm.originPath);
    };
    addDirect(activeVideo.currentSrc);
    addDirect(activeVideo.src);
    try {
      if (typeof activeVideo.querySelectorAll === "function") {
        const sources = activeVideo.querySelectorAll("source") || [];
        for (const srcEl of sources) {
          if (!srcEl) continue;
          const attr = typeof srcEl.getAttribute === "function" ? srcEl.getAttribute("src") : "";
          addDirect(attr || srcEl.src);
        }
      }
    } catch (_) {}

    let resourceEntries = [];
    try {
      if (typeof performance !== "undefined" && performance && typeof performance.getEntriesByType === "function") {
        const raw = performance.getEntriesByType("resource");
        if (raw && typeof raw.length === "number") resourceEntries = Array.from(raw);
      }
    } catch (_) {}

    const exactOriginPathLatest = new Map();
    const mediaInitiatorPathLatest = new Map();
    const dirLatest = new Map();
    const setMax = (map, key, val) => {
      if (!map.has(key) || val > map.get(key)) map.set(key, val);
    };

    for (const entry of resourceEntries) {
      if (!entry || typeof entry !== "object" || !entry.name) continue;
      const norm = normalizePlaybackUrl(String(entry.name));
      if (!norm) continue;
      const time = resourceEntryTime(entry);
      if (time < 0) continue;
      const initiator = String(entry.initiatorType || "").toLowerCase();
      setMax(exactOriginPathLatest, norm.originPath, time);
      if (initiator === "video" || initiator === "audio") {
        setMax(mediaInitiatorPathLatest, norm.pathname, time);
      }
      if (norm.dir.length > 1 && isMediaResourceEntry(String(entry.name), initiator)) {
        setMax(dirLatest, norm.dir, time);
      }
    }

    let playingKey = "";
    let playingLatestTime = -1;

    // 1. Direct URL match against activeVideo.currentSrc / src / <source src>
    for (const item of items) {
      if (!isPlaybackTrackableItem(item)) continue;
      const norm = normalizePlaybackUrl(item.url);
      if (norm && directOriginPaths.has(norm.originPath)) {
        playingKey = item.key || item.url;
        playingLatestTime = exactOriginPathLatest.has(norm.originPath)
          ? exactOriginPathLatest.get(norm.originPath)
          : Infinity;
        break;
      }
    }

    // 2. For HLS/DASH manifest candidates on blob/MSE videos, pick most recent resource activity
    if (!playingKey) {
      const rawCurrent = String(activeVideo.currentSrc || activeVideo.src || "").trim();
      const isBlobOrMse = /^blob:/i.test(rawCurrent) || directOriginPaths.size === 0;
      if (isBlobOrMse) {
        for (const item of items) {
          if (!isPlaybackTrackableItem(item) || !isManifestCandidate(item)) continue;
          const norm = normalizePlaybackUrl(item.url);
          if (!norm) continue;
          let activityTime = -1;
          if (exactOriginPathLatest.has(norm.originPath)) {
            activityTime = Math.max(activityTime, exactOriginPathLatest.get(norm.originPath));
          }
          if (norm.dir.length > 1 && dirLatest.has(norm.dir)) {
            activityTime = Math.max(activityTime, dirLatest.get(norm.dir));
          }
          if (activityTime >= 0 && activityTime > playingLatestTime) {
            playingLatestTime = activityTime;
            playingKey = item.key || item.url;
          }
        }
      }
    }

    if (lastPlayingKey && lastPlayingKey !== playingKey) {
      previousPlaybackKeys.add(lastPlayingKey);
    }
    if (playingKey) {
      lastPlayingKey = playingKey;
    }

    let playingAssigned = false;
    for (const item of items) {
      if (!item || typeof item !== "object") continue;
      if (!isPlaybackTrackableItem(item)) {
        item.playbackState = "";
        continue;
      }
      const key = item.key || item.url;
      if (playingKey && key === playingKey && !playingAssigned) {
        item.playbackState = "playing";
        playingAssigned = true;
        continue;
      }
      const norm = normalizePlaybackUrl(item.url);
      const oldMediaTime = norm && mediaInitiatorPathLatest.has(norm.pathname)
        ? mediaInitiatorPathLatest.get(norm.pathname)
        : -1;
      const olderThanPlaying = Boolean(
        playingKey &&
        playingLatestTime >= 0 &&
        oldMediaTime >= 0 &&
        oldMediaTime < playingLatestTime
      );
      if (previousPlaybackKeys.has(key) || olderThanPlaying) {
        item.playbackState = "previous";
      } else {
        item.playbackState = "";
      }
    }
  }

  function buildStreamViewModel(item) {
    const it = item && typeof item === "object" ? item : {};
    const cls = classifyStreamItem(it);
    const explicitQuality = String(it.quality || "").trim().replace(/^quality\s+/i, "").trim();
    const derivedQuality = String(deriveQuality(it) || "").trim().replace(/^quality\s+/i, "").trim();
    let q = "";
    if (CONCRETE_QUALITY_RE.test(explicitQuality)) {
      q = explicitQuality;
    } else if (CONCRETE_QUALITY_RE.test(derivedQuality)) {
      q = derivedQuality;
    } else if (cls.sectionId === "audio") {
      q = "Audio";
    } else if (cls.sectionId === "video" || cls.sectionId === "av") {
      q = it.isDrmProtected ? "DRM" : "Video";
    } else if (cls.sectionId === "subtitles") {
      const subQ = explicitQuality || derivedQuality;
      q = (subQ && !/^(?:stream|file|subtitles?)$/i.test(subQ)) ? subQ : "Subtitles";
    } else if (cls.sectionId === "other") {
      const otherQ = explicitQuality || derivedQuality;
      q = (otherQ && !/^stream$/i.test(otherQ)) ? otherQ : (cls.typeLabel || "File");
    } else {
      q = derivedQuality || "Stream";
    }
    if (cls.sectionId === "audio") {
      q = q.replace(/\s+audio$/i, "").trim();
      if (!q || /^(?:stream|file|audio)$/i.test(q)) q = "Audio";
    }

    const specs = [];
    const rawFps = Number(it.fps || it.frameRate);
    if (Number.isFinite(rawFps) && rawFps > 0) {
      const fpsVal = Math.round(rawFps * 100) / 100;
      specs.push(`${fpsVal}fps`);
    }
    const codecSpec = mapCodecSpec(it.codecs || it.codec, cls.sectionId);
    if (codecSpec) specs.push(codecSpec);

    const rawSize = Number(it.size);
    const hasSize = Number.isFinite(rawSize) && rawSize > 0;
    const sizeLabel = hasSize ? formatFileSize(rawSize) : "\u2014";
    const rawName = String(it.name || "");
    const estimated = Boolean(
      hasSize && (rawName.includes("\u2248") || /\bup to\s+\d/i.test(rawName) || rawName.includes("size measuring") || it.estimated || it.sizeMeasuring)
    );
    const playbackState = (it.playbackState === "playing" || it.playbackState === "previous") ? it.playbackState : "";
    const ariaLabel = `${q}, ${cls.formatLabel}, ${cls.typeLabel}${sizeLabel !== "\u2014" ? `, ${sizeLabel}` : ""}${stateAriaSuffix(playbackState)}`;

    return {
      iconKind: cls.iconKind,
      qualityLabel: q,
      formatLabel: cls.formatLabel,
      typeLabel: cls.typeLabel,
      typeCls: cls.typeCls,
      specs,
      sizeLabel,
      estimated,
      isBest: false,
      playbackState,
      ariaLabel,
      item: it
    };
  }

  function isSyntheticBestRow(item) {
    if (!item || item.isDrmProtected) return false;
    const stream = String(item.stream || "").toLowerCase();
    const quality = String(item.quality || "").trim();
    const name = String(item.name || "");
    return stream === "ytdl" || /^best$/i.test(quality) || name.includes("- Best Quality (");
  }

  function parseStreamHeight(item, vm) {
    const h = Number(item && item.height);
    if (Number.isFinite(h) && h > 0) return h;
    const derived = item ? String(deriveQuality(item) || "") : "";
    const text = `${(vm && vm.qualityLabel) || ""} ${derived} ${(item && item.quality) || ""} ${(item && item.name) || ""}`;
    const m = text.match(/\b(\d{3,4})p\b/i);
    if (m) return Number(m[1]);
    if (/\b8K\b/i.test(text)) return 4320;
    if (/\b4K\b/i.test(text)) return 2160;
    if (/\b2K\b/i.test(text)) return 1440;
    return 0;
  }

  function parseStreamKbps(item, vm) {
    const derived = item ? String(deriveQuality(item) || "") : "";
    const text = `${(vm && vm.qualityLabel) || ""} ${derived} ${(item && item.quality) || ""} ${(item && item.name) || ""}`;
    const m = text.match(/\b(\d+(?:\.\d+)?)\s*kbps\b/i);
    if (m) return Number(m[1]);
    const bw = Number(item && item.bandwidth);
    return Number.isFinite(bw) && bw > 0 ? bw / 1000 : 0;
  }

  function groupStreamsForPanel(items) {
    const list = Array.isArray(items) ? items.filter(Boolean) : [];
    const videoKeyMap = new Map();
    let videoSeq = 0;
    const rawGroups = new Map();

    for (const item of list) {
      const resolvedTitle = resolveMediaDisplayName(item, item.targetVideo || null);
      let gKey;
      if (item.targetVideo && typeof item.targetVideo === "object") {
        if (!videoKeyMap.has(item.targetVideo)) {
          videoKeyMap.set(item.targetVideo, `video:${videoSeq++}`);
        }
        gKey = videoKeyMap.get(item.targetVideo);
      } else {
        gKey = `name:${resolvedTitle.toLowerCase()}`;
      }
      if (!rawGroups.has(gKey)) {
        rawGroups.set(gKey, { key: gKey, title: resolvedTitle, entries: [] });
      } else {
        const g = rawGroups.get(gKey);
        if (/^(?:Video|Audio)$/i.test(g.title) && !/^(?:Video|Audio)$/i.test(resolvedTitle)) {
          g.title = resolvedTitle;
        }
      }
      const cls = classifyStreamItem(item);
      const vm = buildStreamViewModel(item);
      rawGroups.get(gKey).entries.push({ item, vm, sectionId: cls.sectionId });
    }

    const groups = [];
    for (const g of rawGroups.values()) {
      const hasConcreteAv = g.entries.some(
        (e) => e.sectionId === "av" && !isSyntheticBestRow(e.item)
      );

      // Dedupe BEFORE sectioning within the group
      const dedupedMap = new Map();
      let syntheticKept = false;
      for (const entry of g.entries) {
        const synthetic = isSyntheticBestRow(entry.item);
        if (synthetic) {
          if (hasConcreteAv) continue;
          if (syntheticKept) continue;
          syntheticKept = true;
          entry.vm.qualityLabel = "Best";
          entry.vm.ariaLabel = `Best, ${entry.vm.formatLabel}, ${entry.vm.typeLabel}${entry.vm.sizeLabel !== "\u2014" ? `, ${entry.vm.sizeLabel}` : ""}${stateAriaSuffix(entry.vm.playbackState)}`;
        }

        const height = parseStreamHeight(entry.item, entry.vm);
        const fpsSpec = entry.vm.specs.find((s) => s.endsWith("fps")) || "";
        const codecSpec = entry.vm.specs.find((s) => !s.endsWith("fps")) || "";
        const sig = [
          entry.sectionId,
          entry.vm.qualityLabel.toLowerCase(),
          entry.vm.formatLabel,
          height,
          codecSpec,
          fpsSpec,
          entry.vm.playbackState
        ].join("|");

        const existing = dedupedMap.get(sig);
        if (!existing) {
          dedupedMap.set(sig, entry);
        } else {
          const prevSize = Number(existing.item.size) || 0;
          const nextSize = Number(entry.item.size) || 0;
          if (nextSize > prevSize) {
            dedupedMap.set(sig, entry);
          }
        }
      }

      const buckets = { av: [], audio: [], video: [], subtitles: [], other: [] };
      for (const entry of dedupedMap.values()) {
        buckets[entry.sectionId].push(entry);
      }

      const cmpAvOrVideo = (a, b) => {
        const drmA = Boolean(a.item.isDrmProtected);
        const drmB = Boolean(b.item.isDrmProtected);
        if (drmA !== drmB) return drmA ? 1 : -1;
        const hDiff = parseStreamHeight(b.item, b.vm) - parseStreamHeight(a.item, a.vm);
        if (hDiff !== 0) return hDiff;
        return (Number(b.item.size) || 0) - (Number(a.item.size) || 0);
      };
      buckets.av.sort(cmpAvOrVideo);
      buckets.video.sort(cmpAvOrVideo);
      buckets.audio.sort((a, b) => {
        const kDiff = parseStreamKbps(b.item, b.vm) - parseStreamKbps(a.item, a.vm);
        if (kDiff !== 0) return kDiff;
        return (Number(b.item.size) || 0) - (Number(a.item.size) || 0);
      });
      buckets.subtitles.sort((a, b) =>
        a.vm.qualityLabel.localeCompare(b.vm.qualityLabel, undefined, { sensitivity: "base" })
      );

      const bestCandidate = buckets.av.find((e) => !e.item.isDrmProtected)
        || buckets.video.find((e) => !e.item.isDrmProtected)
        || buckets.audio[0]
        || null;
      const bestItemKey = bestCandidate && bestCandidate.item ? (bestCandidate.item.key || "") : "";
      if (bestCandidate) {
        bestCandidate.vm.isBest = true;
      }

      const sections = [];
      for (const def of SECTION_DEFS) {
        const arr = buckets[def.id];
        if (!arr || !arr.length) continue;
        sections.push({
          id: def.id,
          label: def.label,
          items: arr.map((e) => e.vm)
        });
      }

      if (sections.length) {
        groups.push({
          key: g.key,
          title: g.title,
          bestItemKey,
          sections
        });
      }
    }

    return { groups };
  }

  function pillHintFromGroups(grouped, fallbackItems) {
    let bestVm = null;
    const groups = grouped && Array.isArray(grouped.groups) ? grouped.groups : [];
    for (const g of groups) {
      for (const sec of (g.sections || [])) {
        for (const vm of (sec.items || [])) {
          if (vm && vm.isBest) {
            bestVm = vm;
            break;
          }
        }
        if (bestVm) break;
      }
      if (bestVm) break;
    }
    if (!bestVm) return qualityHint(fallbackItems);
    const vmLabel = String(bestVm.qualityLabel || "").trim();
    const isGenericVmLabel = !vmLabel || /^(?:video|audio|stream|streams|file|subtitles?|document|archive|drm)$/i.test(vmLabel);
    let rawQual = vmLabel;
    if (isGenericVmLabel) {
      const fbItems = Array.isArray(fallbackItems) && fallbackItems.length
        ? fallbackItems
        : groups.flatMap((g) => (g.sections || []).flatMap((s) => (s.items || []).map((vm) => vm && vm.item).filter(Boolean)));
      rawQual = bestQuality(fbItems);
    }
    const shortQual = String(rawQual || "").replace(/\s+(?:HD|4K|2K|8K)$/i, "").trim() || "Streams";
    const formattedSize = bestVm.item ? formatFileSize(bestVm.item.size) : "";
    if (formattedSize) {
      const sizeStr = bestVm.estimated ? `~${formattedSize}` : formattedSize;
      return `${shortQual} (${sizeStr})`;
    }
    return shortQual;
  }

  function rowIconSvg(iconKind, isDrm) {
    if (isDrm) {
      return '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.35" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="3.5" y="7" width="9" height="6.5" rx="1.5"/><path d="M5.5 7V5a2.5 2.5 0 0 1 5 0v2"/></svg>';
    }
    switch (iconKind) {
      case "av":
        return '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="2" y="3" width="8.5" height="10" rx="1.5"/><path d="M10.5 6.5 14 4.5v7l-3.5-2"/></svg>';
      case "video":
        return '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="2" y="3.5" width="10" height="9" rx="1.5"/><path d="M2 2.5 14 13.5"/></svg>';
      case "audio":
        return '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" aria-hidden="true"><path d="M3 6v4M6.3 3.5v9M9.7 5v6M13 7v2"/></svg>';
      case "subtitle":
        return '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="2" y="3.5" width="12" height="9" rx="1.5"/><path d="M4.5 9.5h3M9.5 9.5h2M4.5 6.5h2M8.5 6.5h3"/></svg>';
      default:
        return '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 2.5h5.5L13 6v7.5a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1v-10a1 1 0 0 1 1-1Z"/><path d="M9.5 2.5V6H13"/></svg>';
    }
  }

  const DL_BTN_SVG = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M8 2.5v7.5M5 7.5 8 10.5l3-3M3 13h10"/></svg>';
  const SPINNER_BTN_SVG = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" aria-hidden="true"><path d="M8 2.5a5.5 5.5 0 1 1-4.8 2.8"/></svg>';
  const CHECK_BTN_SVG = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3.5 8.5 6.5 11.5 12.5 5"/></svg>';
  const CHEV_RIGHT_SVG = '<svg viewBox="0 0 8 8" width="8" height="8" aria-hidden="true"><path d="M2.75 1.5 5.25 4l-2.5 2.5" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/></svg>';
  const CHEV_DOWN_SVG = '<svg viewBox="0 0 8 8" width="8" height="8" aria-hidden="true"><path d="M1.5 2.75 4 5.25l2.5-2.5" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/></svg>';

  function overlayTitle(activeVideo) {
    try {
      const hostName = location.hostname.toLowerCase();
      if ((hostMatches(hostName, "youtube.com") || hostName === "youtu.be") && cachedYtData && cachedYtData.title) {
        const title = String(cachedYtData.title).trim();
        if (title && title !== "video") return title;
      }
      if (activeVideo) {
        const t = getMediaTitle(activeVideo);
        if (t && t !== "video") return t;
      }
      const raw = String(document.title || "").trim();
      if (raw && !/^(home|twitter|x)$/i.test(raw)) {
        return raw.replace(/\s*[-|]\s*(YouTube|Vimeo|Dailymotion|Twitch|Netflix|Hotstar).*$/i, "").trim() || raw;
      }
    } catch (_) {}
    return getMediaTitle(activeVideo || queryAllDeep("video")[0]) || "video";
  }

  function applyMediaPolicy(raw) {
    if (!raw || typeof raw !== "object") return false;
    const minSizeMb = mediaPolicyApi.normalizeMinSizeMb(raw.mediaPanelMinSizeMb);
    const allowTs = mediaPolicyApi.normalizeAllowTs(raw.mediaPanelAllowTs);
    const changed = minSizeMb !== mediaPolicy.minSizeMb || allowTs !== mediaPolicy.allowTs;
    mediaPolicy.minSizeMb = minSizeMb;
    mediaPolicy.allowTs = allowTs;
    return changed;
  }

  // Returns a filtered copy, so the captured candidate list and the explicit
  // send paths (sendItems) are never mutated. Unknown-size candidates survive
  // the filter, and a threshold of 0 disables suppression.
  function panelCandidatesFor(pool) {
    return mediaPolicyApi.filterCandidates(Array.isArray(pool) ? pool : [], mediaPolicy.allowTs);
  }

  function panelSuppressedFor(pool) {
    return mediaPolicyApi.panelSuppressed(Array.isArray(pool) ? pool : [], mediaPolicy.minSizeMb);
  }

  function getCandidatesForVideo(activeVideo) {
    if (!activeVideo || !candidates.length) return candidates;
    const allVideos = Array.from(queryAllDeep("video")).filter((v) => {
      const r = visibleRectFor(v);
      return r.width >= 80 && r.height >= 45;
    });
    if (allVideos.length <= 1) {
      return candidates;
    }

    const matched = candidates.filter((item) => {
      if (item.targetVideo) {
        return item.targetVideo === activeVideo;
      }
      const info = extractMediaIdentifier(item.url);
      if (info && info.platform === "twitter") {
        const poster = activeVideo.getAttribute("poster") || activeVideo.poster || "";
        if (poster && poster.includes(info.id)) return true;
        const article = activeVideo.closest('article[data-testid="tweet"]');
        if (article && article.innerHTML.includes(info.id)) return true;
        return false;
      }
      return false;
    });

    return matched.length ? matched : candidates;
  }

  function bulkItems() {
    const longestDash = longestDashManifestUrl();
    const activeVideo = pickActiveVideo();
    const pool = panelCandidatesFor(getCandidatesForVideo(activeVideo));
    const validItems = pool.filter((c) => !c.isDrmProtected
      // Short DASH manifests are ad breaks over the same <video>; only the
      // longest manifest's variants belong in a bulk grab.
      && !(c.stream === "dash" && longestDash && c.url !== longestDash));
    if (!validItems.length) return [];

    // Group by video origin/stream so we don't download redundant quality
    // variants of the SAME video, but DO download distinct videos on the page.
    const groups = new Map();
    for (const item of validItems) {
      let groupKey = "default";
      if (item.stream === "youtube") {
        groupKey = "youtube";
      } else if (item.stream === "hls" || item.stream === "dash") {
        try {
          const url = new URL(item.url);
          groupKey = `${item.stream}:${url.origin}${url.pathname.replace(/\/(avc1|vid|segments?|[0-9x]+|manifest|\.m3u8).*/, "")}`;
        } catch (_) {
          groupKey = `${item.stream}:${item.name.split("-")[0]}`;
        }
      } else {
        groupKey = item.url;
      }
      if (!groups.has(groupKey)) groups.set(groupKey, []);
      groups.get(groupKey).push(item);
    }

    const toDownload = [];
    for (const groupList of groups.values()) {
      if (groupList.length === 1) {
        toDownload.push(groupList[0]);
        continue;
      }
      const bestVideo = groupList.find((v) => v.kind === "video") || groupList[0];
      toDownload.push(bestVideo);
      const audio = groupList.find((v) => (v.kind === "music" || v.kind === "audio") && v !== bestVideo);
      if (audio) toDownload.push(audio);
      groupList
        .filter((v) => (v.kind === "sub" || v.mediaType === "sub") && v !== bestVideo && v !== audio)
        .forEach((sub) => toDownload.push(sub));
    }
    return toDownload;
  }

  function downloadAll() {
    expanded = false;
    render();
    const items = bulkItems();
    if (!items.length) {
      showToast("Streams are protected by DRM and cannot be downloaded.", 4000);
      return;
    }
    sendItems(items);
  }

  function schedulePosition() {
    if (positionFrame) return;
    positionFrame = requestAnimationFrame(() => {
      positionFrame = 0;
      updatePosition();
      updateDim();
    });
  }

  function updateDim() {
    const root = shadow.querySelector(".rea-root");
    if (!root) return;
    const idle = Date.now() - lastPointerAt > 2600;
    const dim = !expanded && !hoveringHost && !isDragging && (idle || overNativeControls);
    root.classList.toggle("is-dim", dim);
  }

  function placePanel(x, y) {
    host.style.display = "block";
    const vw = Number(window.innerWidth) || 1280;
    const vh = Number(window.innerHeight) || 720;
    const pill = shadow.querySelector(".rea-pill");
    const popover = shadow.querySelector(".rea-popover");
    const pillW = pill && Number.isFinite(pill.offsetWidth) ? pill.offsetWidth : 160;
    const pillH = pill && Number.isFinite(pill.offsetHeight) ? pill.offsetHeight : 32;
    const popH = popover && Number.isFinite(popover.offsetHeight) ? popover.offsetHeight : 0;
    const margin = 8;
    const overlayWidth = expanded && popover && Number.isFinite(popover.offsetWidth) ? Math.max(popover.offsetWidth, pillW) : pillW;
    const maxX = Math.max(margin, vw - margin - overlayWidth);
    x = Math.min(Math.max(margin, x), maxX);

    if (popover) {
      const below = y + pillH + 4 + popH;
      const fitsAbove = y - 4 - popH >= margin;
      const up = Boolean(expanded) && below > vh - margin && fitsAbove;
      popover.classList.toggle("rea-up", up);
      if (!up && expanded && below > vh - margin) {
        y = vh - margin - pillH - 4 - popH;
      }
    }
    y = Math.max(margin, y);
    y = Math.min(y, Math.max(margin, vh - margin - pillH));

    panelX = Math.round(x);
    panelY = Math.round(y);
    host.style.transform = `translate3d(${panelX}px, ${panelY}px, 0)`;
    return { x: panelX, y: panelY };
  }

  function updatePosition() {
    const video = pickActiveVideo();
    const activeCandidates = panelCandidatesFor(getCandidatesForVideo(video));
    if (dismissed || !activeCandidates.length || panelSuppressedFor(activeCandidates)) {
      host.style.display = "none";
      return;
    }
    if (isDragging) return;
    // A dragged panel keeps its viewport position until double-clicked.
    if (customPosition) {
      customPosition = placePanel(customPosition.x, customPosition.y);
      return;
    }

    if (!video) {
      let hasFrames = false;
      try {
        hasFrames = document.querySelectorAll("iframe, frame").length > 0;
      } catch (_) {}
      if (isTopFrame && !hasFrames) {
        const vw = Number(window.innerWidth) || 1280;
        placePanel(Math.max(8, vw - 200), 16);
        return;
      }
      host.style.display = "none";
      return;
    }
    const rect = anchorRectFor(video);
    if (rect.width < 80 || rect.height < 45) {
      host.style.display = "none";
      return;
    }
    // Anchor to the part of the player that is actually on screen so a
    // partially scrolled player never sends the overlay off-viewport.
    const visible = visibleRectFor(video);
    if (visible.width < 80 || visible.height < 45) {
      host.style.display = "none";
      return;
    }

    if (resizeObserver) {
      const anchor = playerContainerFor(video) || video;
      if (observedVideo !== anchor) {
        try {
          resizeObserver.disconnect();
          resizeObserver.observe(video);
          if (anchor !== video) resizeObserver.observe(anchor);
        } catch (_) {}
        observedVideo = anchor;
      }
    }

    const pad = 12;
    placePanel(visible.left + pad, visible.top + pad);
  }

  function resetPanelPosition() {
    if (!customPosition) return;
    customPosition = null;
    updatePosition();
  }

  function startPanelDrag(event) {
    if (event.button !== 0 || helpOpen || isDragging) return;
    const pointerId = event.pointerId;
    const startX = event.clientX;
    const startY = event.clientY;
    const startPanelX = panelX;
    const startPanelY = panelY;
    let active = true;
    hasDragged = false;

    const onMove = (moveEvent) => {
      if (!active || moveEvent.pointerId !== pointerId) return;
      const dx = moveEvent.clientX - startX;
      const dy = moveEvent.clientY - startY;
      if (!hasDragged) {
        if (Math.abs(dx) < 4 && Math.abs(dy) < 4) return;
        hasDragged = true;
        isDragging = true;
        const root = shadow.querySelector(".rea-root");
        if (root) root.classList.add("is-dragging");
      }
      moveEvent.preventDefault();
      customPosition = placePanel(startPanelX + dx, startPanelY + dy);
    };

    const finish = () => {
      if (!active) return;
      active = false;
      window.removeEventListener("pointermove", onMove, true);
      window.removeEventListener("pointerup", finish, true);
      window.removeEventListener("pointercancel", finish, true);
      window.removeEventListener("blur", finish, true);
      if (!hasDragged) return;
      isDragging = false;
      suppressClickUntil = Date.now() + 250;
      const root = shadow.querySelector(".rea-root");
      if (root) root.classList.remove("is-dragging");
    };

    window.addEventListener("pointermove", onMove, true);
    window.addEventListener("pointerup", finish, true);
    window.addEventListener("pointercancel", finish, true);
    window.addEventListener("blur", finish, true);
  }

  function attachPanelDrag(surface, excludeSelector) {
    surface.addEventListener("pointerdown", (event) => {
      if (event.button !== 0 || helpOpen) return;
      const target = event.target;
      if (target && target.closest && target.closest(excludeSelector)) return;
      event.stopPropagation();
      startPanelDrag(event);
    });
  }

  function ensureHelpHost() {
    if (helpHost) return;
    const candidate = document.createElement("div");
    candidate.setAttribute("data-gannet-help", "");
    setHostStyle(candidate, "all: initial; position: fixed; inset: 0; z-index: 2147483647; display: none; pointer-events: none;");
    let candidateShadow = null;
    try {
      candidateShadow = candidate.attachShadow({ mode: "open" });
    } catch (_) {}
    if (!candidateShadow) return;
    helpHost = candidate;
    helpShadow = candidateShadow;
    helpShadow.addEventListener("keydown", (event) => {
      if (event.key === "Escape") {
        event.preventDefault();
        event.stopPropagation();
        closeHelp();
        return;
      }
      if (event.key !== "Tab") return;
      const focusables = Array.from(helpShadow.querySelectorAll("button"));
      if (!focusables.length) return;
      const first = focusables[0];
      const last = focusables[focusables.length - 1];
      if (event.shiftKey && helpShadow.activeElement === first) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && helpShadow.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    });
    (document.documentElement || document.body).appendChild(helpHost);
  }

  function buildHelpDialog() {
    const style = document.createElement("style");
    style.textContent = HELP_CSS;

    const layer = document.createElement("div");
    layer.className = "rea-help-layer";
    layer.addEventListener("click", (event) => {
      event.stopPropagation();
      if (event.target === layer) closeHelp();
    });

    const dialog = document.createElement("div");
    dialog.className = "rea-help-dialog";
    dialog.setAttribute("role", "dialog");
    dialog.setAttribute("aria-modal", "true");
    dialog.setAttribute("aria-labelledby", "rea-help-title");
    dialog.setAttribute("aria-describedby", "rea-help-copy");

    const head = document.createElement("div");
    head.className = "rea-help-head";
    const title = document.createElement("div");
    title.className = "rea-help-title";
    title.id = "rea-help-title";
    title.textContent = "Gannet Download Panel";
    const close = document.createElement("button");
    close.type = "button";
    close.className = "rea-help-close";
    close.title = "Close help";
    close.setAttribute("aria-label", "Close help");
    close.textContent = "\u00D7";
    close.addEventListener("click", (event) => {
      event.stopPropagation();
      closeHelp();
    });
    head.append(title, close);

    const body = document.createElement("div");
    body.className = "rea-help-body";
    body.id = "rea-help-copy";
    const icon = document.createElement("span");
    icon.className = "rea-help-icon";
    icon.innerHTML = '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M8 7.2v4.2" fill="none" stroke="#FFFFFF" stroke-width="1.7" stroke-linecap="round"/><circle cx="8" cy="4.75" r="1" fill="#FFFFFF"/></svg>';
    const copy = document.createElement("div");
    copy.className = "rea-help-copy";
    [
      "This is the Gannet download panel. It appears automatically when the page exposes video or audio streams.",
      "Click <strong>Download</strong> to list every captured stream: video qualities, audio tracks, subtitles, and other files, each with its type and quality or language. Choose a row to queue it; <strong>Download all</strong> grabs the best video with its audio, every subtitle track, and the other listed files.",
      "Drag the panel anywhere with the mouse pointer. Double-click its surface to restore the initial position.",
      "The panel stays clear of the native controls and dims while you use them. Press <strong>\u00D7</strong> to hide it for this page; it returns after a reload."
    ].forEach((html) => {
      const paragraph = document.createElement("p");
      paragraph.innerHTML = html;
      copy.appendChild(paragraph);
    });
    body.append(icon, copy);

    const foot = document.createElement("div");
    foot.className = "rea-help-foot";
    const ok = document.createElement("button");
    ok.type = "button";
    ok.className = "rea-help-ok";
    ok.textContent = "OK";
    ok.addEventListener("click", (event) => {
      event.stopPropagation();
      closeHelp();
    });
    foot.appendChild(ok);

    dialog.append(head, body, foot);
    layer.appendChild(dialog);
    return { style, layer };
  }

  function openHelp() {
    if (expanded) {
      expanded = false;
      render();
    }
    ensureHelpHost();
    if (!helpHost || !helpShadow) return;
    const { style, layer } = buildHelpDialog();
    helpShadow.replaceChildren(style, layer);
    if (helpHost.style) helpHost.style.display = "block";
    helpOpen = true;
    const ok = helpShadow.querySelector(".rea-help-ok");
    if (ok) {
      try { ok.focus({ preventScroll: true }); } catch (_) {}
    }
  }

  function closeHelp() {
    if (!helpOpen) return;
    helpOpen = false;
    if (helpHost && helpHost.style) helpHost.style.display = "none";
    if (helpShadow) helpShadow.replaceChildren();
    const button = shadow.querySelector(".rea-foothelp") || shadow.querySelector(".rea-trigger");
    if (button) {
      try { button.focus({ preventScroll: true }); } catch (_) {}
    }
  }

  function render() {
    const activeVideo = pickActiveVideo();
    const activeCandidates = panelCandidatesFor(getCandidatesForVideo(activeVideo));
    applyPlaybackStates(activeCandidates, activeVideo);
    for (const c of candidates) {
      if (c && !activeCandidates.includes(c)) c.playbackState = "";
    }
    const activeVidId = activeVideo ? (activeVideo.getAttribute("poster") || activeVideo.currentSrc || activeVideo.src || "v") : "";
    const activeDur = activeVideo && Number.isFinite(activeVideo.duration) && activeVideo.duration > 0 ? Math.floor(activeVideo.duration) : 0;

    const signature = [
      dismissed ? "1" : "0",
      expanded ? "1" : "0",
      otherExpanded ? "1" : "0",
      Array.from(collapsedGroups).sort().join(","),
      doneDownloadKey,
      mediaPolicy.minSizeMb,
      mediaPolicy.allowTs ? "1" : "0",
      toastMessage,
      overlayTitle(activeVideo),
      activeVidId,
      activeDur,
      activeCandidates.map((c) => [
        c.key,
        c.quality || "",
        c.format || "",
        c.size || 0,
        c.sizeMeasuring ? 1 : 0,
        c.isDrmProtected ? 1 : 0,
        c.mediaType || "",
        c.kind || "",
        c.name || "",
        c.playbackState || ""
      ].join("~")).join("|")
    ].join("||");

    if (signature === lastRenderSignature && shadow.querySelector(".rea-root")) {
      updatePosition();
      return;
    }
    lastRenderSignature = signature;

    shadow.replaceChildren();
    const style = document.createElement("style");
    style.textContent = CSS;
    shadow.appendChild(style);

    if (dismissed || !activeCandidates.length || panelSuppressedFor(activeCandidates)) {
      updatePosition();
      return;
    }

    const grouped = groupStreamsForPanel(activeCandidates);

    const root = document.createElement("div");
    root.className = "rea-root" + (isDragging ? " is-dragging" : "");

    const pill = document.createElement("div");
    pill.className = "rea-pill" + (expanded ? " is-expanded" : "");

    const trigger = document.createElement("button");
    trigger.type = "button";
    trigger.className = "rea-trigger";
    trigger.title = expanded ? "Hide Gannet streams" : "Show Gannet streams";
    trigger.setAttribute("aria-expanded", expanded ? "true" : "false");
    trigger.setAttribute("aria-label", "Download with Gannet");

    const badge = document.createElement("span");
    badge.className = "rea-badge";
    badge.innerHTML = '<svg viewBox="0 0 12 12" aria-hidden="true"><path d="M6 1.5v5.6M3.4 4.9 6 7.5l2.6-2.6" fill="none" stroke="#FFFFFF" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"/><path d="M2.4 9.9h7.2" fill="none" stroke="#FFFFFF" stroke-width="1.5" stroke-linecap="round"/></svg>';

    const label = document.createElement("span");
    label.className = "rea-label";
    label.textContent = "Download";

    const hint = document.createElement("span");
    hint.className = "rea-hint";
    const hintText = document.createElement("span");
    hintText.textContent = pillHintFromGroups(grouped, activeCandidates);
    hint.append(hintText);

    function togglePanelExpanded() {
      if (Date.now() < suppressClickUntil) {
        suppressClickUntil = 0;
        return;
      }
      if (!activeCandidates.length) {
        showToast("Play the video to capture download link.", 3500);
        return;
      }
      triggerClickExpanded = expanded;
      expanded = !expanded;
      if (expanded) {
        requestMeasurements();
        scan();
      } else {
        render();
      }
    }

    trigger.append(badge, label, hint);
    trigger.addEventListener("click", (event) => {
      event.stopPropagation();
      if (Date.now() < suppressClickUntil) {
        suppressClickUntil = 0;
        return;
      }
      if (event.detail > 1) {
        if (triggerClickExpanded !== null) {
          expanded = triggerClickExpanded;
          triggerClickExpanded = null;
        }
        customPosition = null;
        render();
        return;
      }
      togglePanelExpanded();
    });

    const chevBtn = document.createElement("button");
    chevBtn.type = "button";
    chevBtn.className = "rea-chevbtn";
    chevBtn.title = expanded ? "Hide downloads" : "Show downloads";
    chevBtn.setAttribute("aria-label", expanded ? "Hide downloads" : "Show downloads");
    chevBtn.setAttribute("aria-expanded", expanded ? "true" : "false");
    chevBtn.innerHTML = '<span class="rea-chev"><svg viewBox="0 0 8 8" width="7" height="7" aria-hidden="true"><path d="M1.5 2.75 4 5.25l2.5-2.5" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/></svg></span>';
    chevBtn.addEventListener("click", (event) => {
      event.stopPropagation();
      togglePanelExpanded();
    });

    const divider = document.createElement("div");
    divider.className = "rea-divider";

    const dismiss = document.createElement("button");
    dismiss.type = "button";
    dismiss.className = "rea-dismiss";
    dismiss.title = "Hide Gannet";
    dismiss.setAttribute("aria-label", "Hide Gannet");
    dismiss.textContent = "\u00D7";
    dismiss.addEventListener("click", (event) => {
      event.stopPropagation();
      dismissed = true;
      expanded = false;
      customPosition = null;
      render();
    });

    pill.append(trigger, chevBtn, divider, dismiss);
    attachPanelDrag(pill, ".rea-dismiss, .rea-chevbtn");
    pill.addEventListener("dblclick", (event) => {
      if (event.target.closest("button")) return;
      event.stopPropagation();
      resetPanelPosition();
    });
    root.appendChild(pill);

    if (expanded) {
      const popover = document.createElement("div");
      popover.className = "rea-popover";
      popover.setAttribute("role", "dialog");
      popover.setAttribute("aria-label", "Gannet streams");
      attachPanelDrag(popover, ".rea-all, .rea-row, .rea-list, button");
      popover.addEventListener("dblclick", (event) => {
        if (event.target.closest(".rea-row, .rea-all, .rea-list, button")) return;
        event.stopPropagation();
        resetPanelPosition();
      });

      const head = document.createElement("div");
      head.className = "rea-head";
      const headText = document.createElement("div");
      headText.className = "rea-head-text";

      const title = document.createElement("div");
      title.className = "rea-title";
      const headerDisplayTitle = grouped.groups.length === 1
        ? grouped.groups[0].title
        : resolveMediaDisplayName(activeCandidates[0] || null, activeVideo);
      title.textContent = headerDisplayTitle;
      title.title = headerDisplayTitle;

      let playableCount = 0;
      for (const g of grouped.groups) {
        for (const sec of g.sections) {
          if (sec.id !== "other") playableCount += sec.items.length;
        }
      }
      const clockDur = activeVideo && activeVideo.duration > 0 ? formatClockDuration(activeVideo.duration) : "";
      const subtitleParts = [];
      if (clockDur) subtitleParts.push(clockDur);
      subtitleParts.push(`${playableCount} streams`);
      const subtitle = document.createElement("div");
      subtitle.className = "rea-subtitle";
      subtitle.textContent = subtitleParts.join(" \u00B7 ");

      headText.append(title, subtitle);

      const allButton = document.createElement("button");
      allButton.type = "button";
      allButton.className = "rea-all";
      allButton.textContent = "Download all";
      allButton.addEventListener("click", (event) => {
        event.stopPropagation();
        event.preventDefault();
        downloadAll();
      });
      head.append(headText, allButton);
      popover.appendChild(head);

      if (toastMessage) {
        const toast = document.createElement("div");
        toast.className = "rea-toast rea-toast-inline";
        toast.textContent = toastMessage;
        popover.appendChild(toast);
      }

      const list = document.createElement("div");
      list.className = "rea-list";

      const buildRowElement = (vm) => {
        const item = vm.item;
        const row = document.createElement("div");
        row.className = "rea-row" + (item.isDrmProtected ? " is-disabled" : "");
        row.setAttribute("role", "button");
        row.tabIndex = item.isDrmProtected ? -1 : 0;
        row.setAttribute("aria-label", vm.ariaLabel);
        row.title = item.isDrmProtected
          ? "This stream is protected by DRM (Digital Rights Management) encryption and cannot be downloaded."
          : (item.name || vm.ariaLabel);

        const iconCell = document.createElement("span");
        iconCell.className = "rea-icon";
        iconCell.innerHTML = rowIconSvg(vm.iconKind, Boolean(item.isDrmProtected));

        const main = document.createElement("div");
        main.className = "rea-main";

        const line1 = document.createElement("div");
        line1.className = "rea-line1";
        const qText = document.createElement("span");
        qText.className = "rea-qtext";
        qText.textContent = vm.qualityLabel;
        line1.appendChild(qText);
        if (vm.playbackState === "playing" || vm.playbackState === "previous") {
          const statePill = document.createElement("span");
          statePill.className = `rea-state ${vm.playbackState === "playing" ? "is-playing" : "is-previous"}`;
          statePill.textContent = vm.playbackState === "playing" ? "Playing" : "Previous";
          line1.appendChild(statePill);
        }
        if (vm.isBest) {
          const bestPill = document.createElement("span");
          bestPill.className = "rea-best";
          bestPill.textContent = "Best";
          line1.appendChild(bestPill);
        }

        const meta = document.createElement("div");
        meta.className = "rea-meta";
        const formatText = document.createElement("span");
        formatText.className = "rea-fmt";
        formatText.textContent = vm.formatLabel;
        meta.appendChild(formatText);

        const mux = document.createElement("span");
        mux.className = `rea-mux ${vm.typeCls}`;
        mux.textContent = vm.typeLabel;
        meta.appendChild(mux);

        for (const spec of vm.specs) {
          const specChip = document.createElement("span");
          specChip.className = "rea-spec";
          specChip.textContent = spec;
          meta.appendChild(specChip);
        }

        main.append(line1, meta);

        const tailZone = document.createElement("div");
        tailZone.className = "rea-tail";

        const sizeBlock = document.createElement("span");
        sizeBlock.className = "rea-size";
        sizeBlock.textContent = (vm.estimated && vm.sizeLabel !== "\u2014") ? `~${vm.sizeLabel}` : vm.sizeLabel;
        tailZone.appendChild(sizeBlock);

        if (!item.isDrmProtected) {
          const isDone = Boolean(doneDownloadKey && item.key && doneDownloadKey === item.key);
          const dlBtn = document.createElement("button");
          dlBtn.type = "button";
          dlBtn.className = "rea-dlbtn" + (isDone ? " is-done" : "");
          dlBtn.title = "Download";
          dlBtn.setAttribute("aria-label", `Download ${vm.ariaLabel}`);
          dlBtn.innerHTML = isDone ? CHECK_BTN_SVG : DL_BTN_SVG;
          dlBtn.addEventListener("click", (event) => {
            event.stopPropagation();
            event.preventDefault();
            if (item.isDrmProtected || dlBtn.dataset.busy === "1") return;
            dlBtn.dataset.busy = "1";
            dlBtn.setAttribute("aria-busy", "true");
            dlBtn.classList.add("is-busy");
            dlBtn.innerHTML = SPINNER_BTN_SVG;
            doneDownloadKey = item.key || "";
            sendItems([item]);
            if (isContextInvalidated()) {
              doneDownloadKey = "";
              dlBtn.classList.remove("is-busy");
              dlBtn.removeAttribute("aria-busy");
              delete dlBtn.dataset.busy;
              dlBtn.innerHTML = DL_BTN_SVG;
              return;
            }
            dlBtn.classList.remove("is-busy");
            dlBtn.classList.add("is-done");
            dlBtn.setAttribute("aria-busy", "false");
            dlBtn.innerHTML = CHECK_BTN_SVG;
            setTimeout(() => {
              doneDownloadKey = "";
              if (isContextInvalidated()) return;
              expanded = false;
              render();
            }, 700);
          });
          tailZone.appendChild(dlBtn);
        }

        row.append(iconCell, main, tailZone);
        row.addEventListener("click", (event) => {
          event.stopPropagation();
          event.preventDefault();
          if (item.isDrmProtected) {
            showToast("Protected by DRM (Digital Rights Management). Cannot be downloaded.", 4000);
            return;
          }
          expanded = false;
          render();
          sendItems([item]);
        });
        row.addEventListener("keydown", (event) => {
          if (event.target && event.target !== row && event.target.closest && event.target.closest(".rea-dlbtn")) return;
          if (event.key === "Enter" || event.key === " ") {
            event.preventDefault();
            row.click();
          }
        });
        return row;
      };

      const multiGroup = grouped.groups.length > 1;
      for (const group of grouped.groups) {
        let container = list;
        if (multiGroup) {
          const isCollapsed = collapsedGroups.has(group.key);
          const groupBtn = document.createElement("button");
          groupBtn.type = "button";
          groupBtn.className = "rea-group-btn";
          groupBtn.setAttribute("aria-expanded", isCollapsed ? "false" : "true");

          const chev = document.createElement("span");
          chev.className = "rea-group-chev";
          chev.innerHTML = CHEV_DOWN_SVG;
          const gName = document.createElement("span");
          gName.className = "rea-group-name";
          gName.textContent = group.title;
          gName.title = group.title;
          const gCount = document.createElement("span");
          gCount.className = "rea-group-count";
          const totalInGroup = group.sections.reduce((acc, s) => acc + s.items.length, 0);
          gCount.textContent = String(totalInGroup);
          groupBtn.append(chev, gName, gCount);

          const groupBody = document.createElement("div");
          groupBody.className = "rea-group-body" + (isCollapsed ? " is-hidden" : "");

          groupBtn.addEventListener("click", (event) => {
            event.stopPropagation();
            if (collapsedGroups.has(group.key)) {
              collapsedGroups.delete(group.key);
              groupBtn.setAttribute("aria-expanded", "true");
              groupBody.classList.remove("is-hidden");
            } else {
              collapsedGroups.add(group.key);
              groupBtn.setAttribute("aria-expanded", "false");
              groupBody.classList.add("is-hidden");
            }
          });

          list.append(groupBtn, groupBody);
          container = groupBody;
        }

        for (const section of group.sections) {
          if (section.id === "other") {
            const otherToggle = document.createElement("button");
            otherToggle.type = "button";
            otherToggle.className = "rea-other-toggle";
            otherToggle.setAttribute("aria-expanded", otherExpanded ? "true" : "false");

            const oChev = document.createElement("span");
            oChev.className = "rea-other-chev";
            oChev.innerHTML = CHEV_RIGHT_SVG;
            const oLabel = document.createElement("span");
            oLabel.textContent = `Other files (${section.items.length})`;
            otherToggle.append(oChev, oLabel);

            const otherBody = document.createElement("div");
            otherBody.className = "rea-other-body" + (otherExpanded ? "" : " is-hidden");
            for (const vm of section.items) {
              otherBody.appendChild(buildRowElement(vm));
            }

            otherToggle.addEventListener("click", (event) => {
              event.stopPropagation();
              otherExpanded = !otherExpanded;
              otherToggle.setAttribute("aria-expanded", otherExpanded ? "true" : "false");
              otherBody.classList.toggle("is-hidden", !otherExpanded);
            });

            container.append(otherToggle, otherBody);
          } else {
            const secTitle = document.createElement("div");
            secTitle.className = "rea-section-title";
            secTitle.textContent = section.label;
            container.appendChild(secTitle);
            for (const vm of section.items) {
              container.appendChild(buildRowElement(vm));
            }
          }
        }
      }

      const foot = document.createElement("div");
      foot.className = "rea-foot";
      const footHelp = document.createElement("button");
      footHelp.type = "button";
      footHelp.className = "rea-foothelp";
      footHelp.title = "About the Gannet download panel";
      footHelp.setAttribute("aria-label", "About the Gannet download panel");
      footHelp.setAttribute("aria-haspopup", "dialog");
      footHelp.textContent = "?";
      footHelp.addEventListener("click", (event) => {
        event.stopPropagation();
        event.preventDefault();
        openHelp();
      });
      foot.appendChild(footHelp);

      popover.append(list, foot);
      root.appendChild(popover);
    } else if (toastMessage) {
      const toast = document.createElement("div");
      toast.className = "rea-toast";
      toast.textContent = toastMessage;
      root.appendChild(toast);
    }

    shadow.appendChild(root);
    updatePosition();
    requestAnimationFrame(updatePosition);
  }

  function scan() {
    const next = collect();
    for (const item of next) {
      if (knownKeys.has(item.key)) continue;
      knownKeys.add(item.key);
    }
    candidates = next;
    host.dataset.count = String(candidates.length);
    host.dataset.streams = String(networkItems.length);
    if (!candidates.length) expanded = false;
    // A manifest can finish parsing while the menu is open; measure it too.
    if (expanded) requestMeasurements();
    render();
    return candidates.map((c) => ({
      key: c.key,
      url: c.url,
      kind: c.kind,
      name: c.name,
      stream: c.stream || "",
      dashVideoId: c.dashVideoId || "",
      dashAudioId: c.dashAudioId || "",
      dashTextId: c.dashTextId || ""
    }));
  }

  let pending = null;
  const schedule = () => {
    if (pending) return;
    pending = setTimeout(() => {
      pending = null;
      scan();
    }, 700);
  };

  new MutationObserver((mutations) => {
    if (isWhatsAppPage) {
      let hasVideo = false;
      for (let i = 0; i < mutations.length; i++) {
        const m = mutations[i];
        if (m.target && m.target.tagName === "VIDEO") { hasVideo = true; break; }
        const added = m.addedNodes;
        if (added) {
          for (let j = 0; j < added.length; j++) {
            const n = added[j];
            if (n.nodeType === 1 && (n.tagName === "VIDEO" || (n.querySelector && n.querySelector("video")))) {
              hasVideo = true;
              break;
            }
          }
        }
        if (hasVideo) break;
      }
      if (!hasVideo) return;
    }
    schedule();
  }).observe(document.documentElement, {
    childList: true,
    subtree: true,
    attributes: true,
    attributeFilter: ["src", "content", "href"]
  });

  document.addEventListener("scroll", schedulePosition, { passive: true, capture: true });
  window.addEventListener("resize", schedulePosition, { passive: true });

  // Dim the pill when the pointer is idle or resting on the host player's
  // native controls; restore it when the pointer approaches the overlay.
  document.addEventListener("pointermove", (event) => {
    if (isWhatsAppPage) return;
    lastPointerAt = Date.now();
    overNativeControls = isNativeControlsTarget(event.target);
    updateDim();
  }, { passive: true, capture: true });

  shadow.addEventListener("pointerover", () => {
    hoveringHost = true;
    updateDim();
  });
  shadow.addEventListener("pointerout", (event) => {
    const to = event.relatedTarget;
    if (!to || (to instanceof Node && !shadow.contains(to))) {
      hoveringHost = false;
      lastPointerAt = Date.now();
      updateDim();
    }
  });
  setInterval(() => {
    if (isWhatsAppPage) return;
    updateDim();
  }, 700);

  // Track hover over video elements and containers
  document.addEventListener("mouseover", (e) => {
    const path = typeof e.composedPath === "function" ? e.composedPath() : [];
    const target = (path && path[0]) || e.target;
    if (!target) return;
    if (target === host || (host.contains && host.contains(target))) {
      if (hoverHideTimer) { clearTimeout(hoverHideTimer); hoverHideTimer = null; }
      return;
    }
    const v = target.tagName === "VIDEO" ? target : (typeof target.closest === "function" ? target.closest("video, .html5-video-player") : null);
    if (v) {
      const vidEl = v.tagName === "VIDEO" ? v : v.querySelector("video");
      if (vidEl) {
        hoveredVideo = vidEl;
        if (hoverHideTimer) { clearTimeout(hoverHideTimer); hoverHideTimer = null; }
        schedulePosition();
      }
    }
  }, { passive: true });

  document.addEventListener("mouseout", (e) => {
    if (hoveredVideo && (e.target === hoveredVideo || (hoveredVideo.contains && hoveredVideo.contains(e.target)))) {
      if (hoverHideTimer) clearTimeout(hoverHideTimer);
      hoverHideTimer = setTimeout(() => {
        hoveredVideo = null;
        schedulePosition();
      }, 2000);
    }
  }, { passive: true });

  document.addEventListener("play", () => schedulePosition(), true);
  document.addEventListener("pause", () => schedulePosition(), true);
  document.addEventListener("ended", () => schedulePosition(), true);

  // Normal bubbling phase click listener on document to close the popover.
  document.addEventListener("click", (e) => {
    if (helpOpen || !expanded) return;
    const path = typeof e.composedPath === "function" ? e.composedPath() : [];
    if (!path.includes(host)) {
      expanded = false;
      render();
    }
  });

  window.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && helpOpen) {
      closeHelp();
      return;
    }
    if (e.key === "Escape" && expanded) {
      expanded = false;
      render();
    }
  });

  function handleUrlChange() {
    const curUrl = location.href;
    const curVid = getYouTubeVideoId();
    if (curUrl === lastUrl && (!curVid || curVid === lastVideoId)) return;
    lastUrl = curUrl;
    lastVideoId = curVid;
    if (helpOpen) closeHelp();
    customPosition = null;
    expanded = false;
    dismissed = false;
    otherExpanded = false;
    collapsedGroups.clear();
    doneDownloadKey = "";
    cachedYtData = null;
    try { document.documentElement.removeAttribute("data-gannet-yt"); } catch (_) {}
    clearStreams();
    try {
      if (typeof chrome !== "undefined" && chrome.runtime && chrome.runtime.sendMessage) {
        chrome.runtime.sendMessage({ type: "gannet-streams-clear" }, () => {});
      }
    } catch (_) {}
    window.dispatchEvent(new CustomEvent("gannet:query-yt-formats"));
    scan();
    refreshStreams();
  }

  window.addEventListener("popstate", handleUrlChange);
  window.addEventListener("yt-navigate-finish", handleUrlChange);
  window.addEventListener("yt-page-data-updated", handleUrlChange);
  setInterval(() => {
    if (isWhatsAppPage) return;
    handleUrlChange();
  }, 250);
  setInterval(() => {
    if (isWhatsAppPage) return;
    refreshStreams();
  }, 2500);

  // Instantly poll captured media when video playback starts
  document.addEventListener("play", () => {
    if (isWhatsAppPage) return;
    handleUrlChange();
    refreshStreams();
    schedule();
    setTimeout(refreshStreams, 400);
    setTimeout(refreshStreams, 1200);
  }, true);
  document.addEventListener("playing", () => {
    if (isWhatsAppPage) return;
    handleUrlChange();
    refreshStreams();
    schedule();
    setTimeout(refreshStreams, 500);
  }, true);
  document.addEventListener("pause", () => {
    if (isWhatsAppPage) return;
    schedule();
  }, true);
  document.addEventListener("loadedmetadata", () => {
    if (isWhatsAppPage) return;
    schedule();
  }, true);
  document.addEventListener("emptied", () => {
    if (isWhatsAppPage) return;
    schedule();
  }, true);
  document.addEventListener("timeupdate", () => {
    if (isWhatsAppPage) return;
    if (!candidates.length) refreshStreams();
  }, true);

  // Test surface: Playwright can scan/render without a live extension runtime.
  window.__gannetMedia = {
    scan,
    render,
    openHelp,
    closeHelp,
    helpOpen: () => helpOpen,
    expandPanel: () => {
      expanded = true;
      requestMeasurements();
      scan();
    },
    requestMeasurements,
    setMeasuredSize: (url, videoId, audioId, bytes, container) => {
      measuredSizes.set(measureKey(url, videoId, audioId), {
        at: Date.now(),
        bytes: Math.round(Number(bytes) || 0),
        quality: "",
        durationSec: 0,
        container: typeof container === "string" ? container.trim().toLowerCase() : ""
      });
      scan();
    },
    setMediaPolicy: (minSizeMb, allowTs) => {
      applyMediaPolicy({ mediaPanelMinSizeMb: minSizeMb, mediaPanelAllowTs: allowTs });
      scan();
    },
    mediaPolicy: () => ({ ...mediaPolicy }),
    panelItems: () => panelCandidatesFor(candidates).map((c) => ({ ...c })),
    panelSuppressed: () => panelSuppressedFor(panelCandidatesFor(candidates)),
    measuredKeys: () => Array.from(measuredSizes.keys()),
    measureState: () => ({
      queued: Array.from(measureQueued),
      pending: Array.from(measurePending),
      active: measureActive,
      epoch: measureEpoch
    }),
    send: (kind) => {
      if (kind === "all" || kind === "both") sendItems(candidates);
      else if (candidates.length) sendItems([candidates[candidates.length - 1]]);
    },
    sendItems,
    setStreams: (items) => {
      networkItems = Array.isArray(items) ? items.slice() : [];
      networkSignature = networkItems.map((item) => item.url).join("\n");
      knownKeys.clear();
      scan();
    },
    setDashManifest: (url, text) => {
      const parsed = parseDashManifest(text);
      if (!parsed) return false;
      dashManifests.set(url, parsed);
      dashRetry.delete(url);
      scan();
      return true;
    },
    setHlsManifest: (url, text) => {
      const parsed = parseHlsMaster(text, url);
      if (!parsed) return false;
      hlsManifests.set(url, parsed);
      hlsRetry.delete(url);
      scan();
      return true;
    },
    parseDashManifest,
    items: () => candidates.map((c) => ({ ...c })),
    host
  };

  function panelParent() {
    const fs = document.fullscreenElement;
    if (fs && fs !== host && fs.tagName !== "VIDEO" && fs.tagName !== "IFRAME") return fs;
    return document.documentElement;
  }
  function attachHost() {
    const parent = panelParent();
    if (host.parentNode !== parent) parent.appendChild(host);
  }
  document.addEventListener("fullscreenchange", attachHost, true);

  const attach = () => {
    if (!document.documentElement) return;
    attachHost();
    scan();
    refreshStreams();
  };
  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", attach, { once: true });
  } else {
    attach();
  }
  if (typeof globalThis !== "undefined") {
    globalThis.__gannetMediaTest = {
      cleanTitle,
      safeFileName,
      formatDownloadFileName,
      decodeHtmlEntities,
      extOf,
      parseTelegramStreamInfo,
      isTelegramSwUrl,
      formatFileSize,
      formatBytes,
      formatClockDuration,
      resolveMediaDisplayName,
      buildStreamViewModel,
      groupStreamsForPanel,
      pillHintFromGroups,
      itemBadge,
      deriveQuality,
      itemFormat,
      itemTitleText,
      getMediaTitle,
      extractEpisodeLabel,
      isPlatformPermalink
    };
  }
})();
