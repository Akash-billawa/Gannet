// Gannet YouTube MAIN-world bridge
// Executes in YouTube's main JavaScript context to extract rich player response
// and video formats across both full page loads, watch pages, and Shorts SPA navigations.
(() => {
  "use strict";

  function hostMatches(host, domain) {
    const h = String(host || "").trim().toLowerCase().replace(/\.$/, "");
    const d = String(domain || "").trim().toLowerCase();
    return !!h && !!d && (h === d || h.endsWith("." + d));
  }

  function getCurrentVideoId() {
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

  function getShortsTitle() {
    try {
      const activeReel = document.querySelector("ytd-reel-video-renderer[is-active], ytd-reel-video-renderer.active, [is-active]");
      if (activeReel) {
        const el = activeReel.querySelector("h2.title, yt-formatted-string.title, [id='title'], h2, .ytd-reel-player-header-renderer .title, .reel-player-header-renderer .title");
        if (el && el.innerText && el.innerText.trim()) {
          return el.innerText.trim();
        }
      }
    } catch (_) {}
    return "";
  }

  function getPlayerResponse(targetVideoId) {
    try {
      // 1. Try movie_player or html5-video-player (dynamic player for currently rendered video)
      const players = [
        document.getElementById("movie_player"),
        document.querySelector("ytd-reel-video-renderer[is-active] .html5-video-player"),
        document.querySelector(".html5-video-player")
      ];
      for (const player of players) {
        if (player && typeof player.getPlayerResponse === "function") {
          const resp = player.getPlayerResponse();
          if (resp && resp.streamingData) {
            const vid = resp.videoDetails && resp.videoDetails.videoId;
            if (!targetVideoId || !vid || vid === targetVideoId) {
              return resp;
            }
          }
        }
      }

      // 2. Check active Short reel renderer internal data
      const activeReel = document.querySelector("ytd-reel-video-renderer[is-active], [is-active]");
      if (activeReel) {
        if (activeReel.playerResponse && activeReel.playerResponse.streamingData) {
          const vid = activeReel.playerResponse.videoDetails && activeReel.playerResponse.videoDetails.videoId;
          if (!targetVideoId || !vid || vid === targetVideoId) {
            return activeReel.playerResponse;
          }
        }
        if (activeReel.data && activeReel.data.playerResponse && activeReel.data.playerResponse.streamingData) {
          const vid = activeReel.data.playerResponse.videoDetails && activeReel.data.playerResponse.videoDetails.videoId;
          if (!targetVideoId || !vid || vid === targetVideoId) {
            return activeReel.data.playerResponse;
          }
        }
      }

      // 3. Fallback to window.ytInitialPlayerResponse ONLY IF its videoId matches targetVideoId
      if (window.ytInitialPlayerResponse && window.ytInitialPlayerResponse.streamingData) {
        const vid = window.ytInitialPlayerResponse.videoDetails && window.ytInitialPlayerResponse.videoDetails.videoId;
        if (!targetVideoId || vid === targetVideoId) {
          return window.ytInitialPlayerResponse;
        }
      }
    } catch (_) {}
    return null;
  }

  function broadcastData() {
    try {
      if (!hostMatches(location.hostname, "youtube.com") && location.hostname !== "youtu.be") return;
      if (!location.pathname.startsWith("/watch") && !location.pathname.startsWith("/shorts") && !location.pathname.startsWith("/live")) {
        return;
      }

      const currentVideoId = getCurrentVideoId();
      const data = getPlayerResponse(currentVideoId);

      // Determine accurate title
      let title = "";
      if (location.pathname.startsWith("/shorts/")) {
        title = getShortsTitle();
      }
      if (!title) {
        const player = document.getElementById("movie_player") || document.querySelector(".html5-video-player");
        if (player && typeof player.getVideoData === "function") {
          const vData = player.getVideoData();
          if (vData && (!currentVideoId || vData.video_id === currentVideoId) && vData.title) {
            title = vData.title;
          }
        }
      }
      if (!title && data && data.videoDetails && data.videoDetails.title) {
        title = data.videoDetails.title;
      }
      if (!title && document.title) {
        title = document.title;
      }

      // Determine accurate duration
      let lengthSeconds = 0;
      if (data && data.videoDetails && data.videoDetails.lengthSeconds) {
        lengthSeconds = parseInt(data.videoDetails.lengthSeconds, 10) || 0;
      }
      if (!lengthSeconds) {
        const activeVideo = document.querySelector("ytd-reel-video-renderer[is-active] video") || document.querySelector("video");
        if (activeVideo && activeVideo.duration > 0) {
          lengthSeconds = Math.round(activeVideo.duration);
        }
      }

      const adaptive = (data && data.streamingData && data.streamingData.adaptiveFormats) || [];
      const formats = (data && data.streamingData && data.streamingData.formats) || [];
      const captions = (data && data.captions && data.captions.playerCaptionsTracklistRenderer && data.captions.playerCaptionsTracklistRenderer.captionTracks) || [];

      const summary = {
        videoId: currentVideoId,
        title: title || document.title || "video",
        duration: lengthSeconds,
        adaptive: adaptive.map((f) => ({
          itag: f.itag,
          mimeType: f.mimeType || "",
          qualityLabel: f.qualityLabel || "",
          contentLength: f.contentLength || "",
          bitrate: f.bitrate || 0,
          averageBitrate: f.averageBitrate || 0,
          width: f.width || 0,
          height: f.height || 0,
          fps: f.fps || 0
        })),
        formats: formats.map((f) => ({
          itag: f.itag,
          mimeType: f.mimeType || "",
          qualityLabel: f.qualityLabel || "",
          contentLength: f.contentLength || "",
          bitrate: f.bitrate || 0,
          width: f.width || 0,
          height: f.height || 0,
          fps: f.fps || 0
        })),
        captions: captions.map((c) => ({
          baseUrl: c.baseUrl || "",
          languageCode: c.languageCode || "",
          name: c.name || {}
        }))
      };

      const hadFormats = adaptive.length > 0 || formats.length > 0;
      lastBroadcastVideoId = currentVideoId;
      lastBroadcastHadFormats = hadFormats;
      lastBroadcastTitle = title;

      document.documentElement.setAttribute("data-gannet-yt", JSON.stringify(summary));
      window.dispatchEvent(new CustomEvent("gannet:yt-data-ready"));
    } catch (_) {}
  }

  // Hook into YouTube navigation and URL updates
  const origPushState = history.pushState;
  history.pushState = function () {
    const ret = origPushState.apply(this, arguments);
    setTimeout(broadcastData, 50);
    setTimeout(broadcastData, 300);
    return ret;
  };

  const origReplaceState = history.replaceState;
  history.replaceState = function () {
    const ret = origReplaceState.apply(this, arguments);
    setTimeout(broadcastData, 50);
    setTimeout(broadcastData, 300);
    return ret;
  };

  window.addEventListener("popstate", () => {
    setTimeout(broadcastData, 50);
    setTimeout(broadcastData, 300);
  });
  window.addEventListener("yt-navigate-finish", () => {
    setTimeout(broadcastData, 100);
    setTimeout(broadcastData, 500);
  });
  window.addEventListener("yt-page-data-updated", () => {
    setTimeout(broadcastData, 100);
  });
  window.addEventListener("gannet:query-yt-formats", broadcastData);

  // Light poll: check if videoId, active reel title, or format readiness changed
  let lastBroadcastVideoId = "";
  let lastBroadcastHadFormats = false;
  let lastBroadcastTitle = "";
  setInterval(() => {
    const curId = getCurrentVideoId();
    const curTitle = location.pathname.startsWith("/shorts/") ? getShortsTitle() : "";
    if (
      (curId && curId !== lastBroadcastVideoId) ||
      (!lastBroadcastHadFormats && curId) ||
      (curTitle && curTitle !== lastBroadcastTitle)
    ) {
      broadcastData();
    }
  }, 300);

  // Initial broadcast
  broadcastData();
})();
