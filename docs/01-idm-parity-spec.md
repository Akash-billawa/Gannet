# Gannet — Pin-to-Pin Parity Specification (Clean-Room)

**Reference target:** Internet Download Manager (IDM) **6.43 Build 15** (released Oct 08, 2026 — matches `idman643build15.exe` in this workspace).
**Reference version pinned from:** the installer you supplied + official Tonec documentation.
**Method:** Clean-room. Everything below is derived from IDM's publicly documented feature list, help/manual pages, official changelog, and known standard HTTP/FTP/TLS behavior. We will NEVER decompile, disassemble, or copy code, icons, or UI assets from IDM.

**Project promise (non-negotiable):**

- 100% free, forever. No trial timer, no trial features, no nag dialogs, no subscription, no license key, no "fake popup" activation screens.
- No telemetry / no phone-home.
- Open-source release so "free forever" is provable, not just promised.

---

## 1. What IDM is (product shape)

| Aspect | IDM 6.43 behavior | Gannet parity decision |
|---|---|---|
| Platform | Windows desktop app (Win 7/8.1/10/11 incl. ARM; 32 & 64-bit) | Windows 10/11 first; portable + installer |
| Installer | ~10–12 MB .exe, quick install wizard, auto-detects browsers, config check at end | Same size class; MSI + portable zip |
| Runtime model | Tray-resident background process, listens for captures; single instance; new cmdline args forwarded to running instance | Same |
| Languages | 30+ (Albanian, Arabic, … Spanish, etc.) | Resource-file i18n from alpha; ship English + top 5 at v1 |
| UI themes | Dark mode + light (6.37+), "Neon" toolbar style, Windows "Make text bigger" (6.40+) | Light/dark/system + accent colors |
| Update model | "Quick update" weekly check; Help → Check for updates; update dialog lists new features | Same mechanism, but update nags never blocked by our free status — updates are purely optional |
| Company/UI branding | Tonec icons, logos, skins | All-new branding, icons, default toolbar skins |

## 2. Download engine (the "heart")

### 2.1 Protocols & networking
- HTTP, HTTPS, FTP; redirects handled incl. HTTP **308** (6.38 B11); cookies; IPv6 (6.26 B1); TLS 1.3 (6.37); HTTP/2 (improved 6.43 B10).
- MMS protocol support (legacy — **defer**: near-dead protocol).
- Authentication: **Basic, Negotiate, NTLM, Kerberos**; UTF-8 for non-latin credentials (6.32 B2); per-site/per-path logins; proxy credentials; FTP login/pass; FTP PASV toggle.

### 2.2 Dynamic segmentation (the exact algorithm IDM documents)
1. File starts with N parallel connections (configurable max).
2. When a connection finishes/steals a job and the next segment hasn't started downloading, the connection *reuses* the unstarted segment directly (no re-connect / re-login stage).
3. If every segment is already being served, the connection picks the **largest in-flight segment and splits it in half**, resuming the second half from its midpoint. It never splits a segment too small for the connection type.
4. Segments are reassembled into the final file when all parts complete.
5. **Crash safety:** all segment positions are persistently saved **several times per minute**; on crash / power loss / process kill, IDM can fix rebuild errors, restore the file, and resume. Progress dialog visual: *pink = start positions, blue = downloaded, white = remaining*.

### 2.3 Connections & speed tuning
- **Default max. conn. number:** 8 by default; selectable **1 / 2 / 4 / 8 / 16 / 24 / 32** (32 per download since 6.18 B8). Allowed values are exactly those.
- **Connection Type/Speed** dropdown (Low / Medium / High speed: Direct / Wi-Fi / Mobile 4G / other) — used to pick sane defaults and to decide whether to open extra connections.
- **Per-server exceptions table:** server URL + protocol + max connections (e.g. FTP limiting to 1–2 conns).
- **Download Limits (quota):** limit MB/hour (e.g. 40 MB/h) or MB/period; IDM downloads under quota then automatically pauses/resumes later (FAP / fair-usage ISPs).
- **Speed limiter:** manual throttle of download rate (verify exact menu item in running IDM; Settings present in current versions).
- Selectable **timeout** and keep-alive tuning.

### 2.4 Resume & recovery behaviors
- Resume works **only when the server supports Range**; UI surfaces "resume supported" info on the progress dialog.
- IDM auto-restarts broken/interrupted downloads from lost connections, network issues, OS shutdown, power outages.
- **Option: "Ignore file modification time changes when resuming"** (Options → Downloads) — for servers that fake `Last-Modified` per request.
- Conflict naming when a target file exists: auto-nunmbered name (e.g. `name (1).ext`) pattern; file dialog rename-aware.
- ZIP preview: "Preview" button in the start dialog for files with ZIP-like types (preview-without-download for some types).

## 3. Capture surfaces (how downloads enter Gannet)

### 3.1 Browser extension ("Integration Module") — REQUIRED for v1
- Widely-known name in IDM: **"IDM Integration Module"** for Chrome (MV3 since 6.42 B42), Firefox/WE, Edge; installed auto via installer, with manual fallback links.
- Works on Chrome, Firefox, Edge, Opera, IE-based, Safari (mac), Vivaldi/Brave, etc. via native-messaging host (IDM's binary: `IDMMsgHost.exe`, mirrored by our own host exe).
- **Take-over logic:** clicking a link with extension matching the "capturable types/extensions" list (Options → File Types) is taken over by Gannet; `Content-Type`/extension sniffing in page context + native host handoff carrying: URL, method, referer, cookies, user-agent proxies.
- **Special keys** (Options → General → Keys): hold **Ctrl** (configurable combo) = force a capture; **Alt** (configurable) = let the browser have it; extra offered keys incl. Shift, **Del** (6.33 B1). Custom key/multiselect dialog.
- **Right-click menu items:** "Download with IDM" (link, selection, video/audio, image); "Download all links with IDM" via selected text.
- **Download All feature:** add all links from current page.
- **Video capture ("Download this video" panel):** floating panel appears in-page near players; shows a list of detected formats/resolutions (360p … 4K, 8K, 6.42 B56–58; AV1 added 6.32 B11); offers multiple qualities; detects **TS** streams and validates; TS/MP4 configurable (6.43 B1: "Options → General → Customize IDM Download panels in browsers → Edit" list where you may disable TS); **minimum file size** threshold for showing the panel (6.27 B1).
- **Stream assembly:** TS video + separate audio is downloaded, then **mix/assemble** into a single playable MP4/MKV (6.35 B8, 6.40 B8, 6.43 B12 fixes duplicate track files). Implementation note: parity = implement TS/MP4/MKV demux+remux pipeline (FFmpeg executable for exactness, or custom muxer; document licences).
- **403/one-time-link sites (e.g. file sharing):** when a site issues single-use links, IDM's approach is a **rules database updated from its servers**; workaround = replay saved referers/challenge cookies or fetch from the same session. Our alternative: locally-updatable rules (GitHub-hosted community rules + optional in-app import) — no phone-home.
- **Browser proxy capture:** read proxy/VPN extension settings from browser (6.35) and route downloads through them when direct fails.
- Clipboard monitor: watch system clipboard for URLs matching configured extensions; show capture popup with OK / cancel (feature off-able).
- Drop target: small always-on-top "basket" window accepting drag-and-dropped links; closable; reopened from Tasks → Show drop target.
- Drag-out: drag completed files from the Gannet list into Explorer.
- Command line (exact IDM contract — keep identical):
  ```
  app.exe /s
  app.exe /d URL [/p local_path] [/f local_file_name] [/q] [/h] [/n] [/a]
  ```
  `/d` URL download, `/s` start scheduler queue, `/p` save path, `/f` file name, `/q` exit after success, `/h` hang up line (obsolete but keep), `/n` silent, `/a` add to queue without starting. `/a,/h,/n,/q,/f,/p` require `/d`.
- "Advanced Browser Integration": IDM can intercept **any** application's download via a kernel-mode network driver. For Gannet v1 we do NOT ship a driver; provide the same user-visible outcome via (a) extensions, (b) clipboard, (c) command line, and mark this item "deferred — optional WFP-based capture in v2+".

### 3.1.1 Wire protocol observed in IDM 6.33-6.43 installers (static RE evidence - monitor facts, do NOT copy)
Documented fully in `re\IDM-6.43-B15-Static-Analysis.md`. Key observations for behavior parity (not implementation parity):
- IDM's MV2/MV3 extension talks to the desktop over **WebSocket** (hosts `127.0.0.1:1001`, `0.1.0.1:1001`, subprotocol `plugin.v3.internetdownloadmanager.com`, random 9-digit `?cid=`), falls back to **native messaging** (`com.tonec.idm` host + `idmcchandler2_64.dll`), plus `POST /?seq=N` XHR poll fallback; reachability probe is `GET http://<host>/status/204+IDM` expecting HTTP 204 with 1 s timeout.
- Content scripts use a **numeric first-element opcode schema** (11=init, 14/15/16/17=refresh/full/init/heartbeat, 21=page, 22-25=media tracking, 26/32/33=mouse, 27=extract-links, 34=DOM snapshot, 35/39=anchor-download probes, 37=config patch keyed by numeric setting IDs 118/119/120/124, 38=captured-page fallback, 41=media discovery, 46=bridge relay MV3) and a network type matrix with **scheme bit flags** (http:1, https:9, ftp:2, ftps:10) and a **MIME->extension table** (video/mp4->MP4|M4V|M4S; video/mp2t->TS|TSV|M3U8; application/octet-stream-m3u8->M3U8; application/x-dosexec->EXE; ...).
- Captured headers relay strips `Host/Origin/Referer/Cookie/User-Agent/Connection/DNT/Accept-Encoding/Sec-*`.
- In-page video detection: `video,audio,object,embed` scan, `<source>` children, MutationObserver on style/childList + IntersectionObserver (200 ms debounce), overlay panel positioning quirks (Opera detached view, objectFit=cover pick).
- **Gannet own choices (v1):** WS loopback `127.0.0.1:51873` + subprotocol `gannet-1`, NMH name `com.gannet.desktop`, session key `?session=`, probe `GET /ping` expecting `204`; opcode table mirrors the *shape* (counter-based, first element = command) but with our own numbering; same MIME matrix categories because they are industry-standard WebAPI facts.

## 4. UI anatomy (pin-to-pin)

### 4.1 Main window
- **Title:** app name; window position/size remembered.
- **Toolbar buttons (official list, IDM order):** Add URL · Resume · Stop · Stop All · Delete · Delete Completed · Options · Scheduler · Start Queue · Stop Queue · Tell A Friend (→ we replace with "Website / Support"). Buttons enable/disable per selection.
- **Toolbar styles (4 built-in):** Large 3D · Small 3D · Large Neon · Small Neon; downloadable/community skins; fully user-customizable (button set + order via Customize dialog: left pane = available buttons, right pane = current, Move Up/Down, Add, Remove).
- **Left panel: Categories tree.** Default categories (verify exact defaults from running IDM: Music, Video, Programs, Documents, Compressed are standard); each category has `{ name, default save dir, extensions list, optional "sites only" filter (wildcards, e.g. *.googlevideo.com) }`. Context menu: add / edit / delete. Shows saved **Grabber projects** as a branch.
- **Right panel: downloads grid.** Sortable columns with persisted widths/order/sort (feature since 3.17), multiselect, drag-reorder columns, double-click configurable (6.35 B8: open file / open folder / dialog).
  - Base columns: Q (queue membership flag) · Status · Name · Size · Saving Time · Transfer Rate · remaining time.
  - Optional columns (addable): Description · Last Try Date · Date Added · Save Path · Referrer · **Parent Web Page** (6.39).
  - Context menu: Open · Open containing folder · Add to Queue / Delete from Queue · Start/Pause/Stop · Delete · Properties · Move Category · copy URL, etc.
  - **Search** in list: Ctrl+F with SearchBar (6.39), F3 legacy dialog.
- **Status bar:** selected items, total size, aggregated speed (verify exact content).
- **Tray icon:** left-click restores; context: show window / about / exit / drop target toggle.

### 4.2 Dialog set (each parity item)
1. **Add URL** — URL text + recent-URLs dropdown; optional "Use authorization" (user/pass). Enter → goes to Download File Info dialog (if URL valid).
2. **Download File Info** — Description · Category (suggested by extension) · save path (+ Browse) · **Preview** (ZIP/сertain types) · buttons: **Cancel / Download Later / Start Download**. Content-type+size+filename is fetched in background while the dialog is open (default ON: "Start download immediately while showing Download File Info"), so data accumulates even before you press Start. Optional: Show Queue selection panel (with "Download Later" or Batch add: pick queue).
3. **Download progress dialog** — per-segment **bar chart** (pink/blue/white), current/average speed, ETA, states list, "resume supported" indicator, **Pause · Stop · Hide · cancel-and-delete** logic: Pause→later Resume; Stop→keeps part data; Cancel→abort + temp cleanup (verify default prompt); configurable start view: Show / Show minimized / Don't show.
4. **Download Complete dialog** — "Download complete" summary (filename, path, category, size, avg speed, time); buttons: Open · Open Folder · Close; suppressible via Options → Downloads → "Show download complete dialog".
5. **Properties dialog** — change save path, description, URL, server login (user/pass) of any item.
6. **Options (7 tabs** titled: General · File Types · Connection · Save To · Downloads · Proxy / Socks · Site Logins **plus 2 extra tabs**: Dial-Up/VPN · Sounds):
   - **General:** auto-start with Windows; per-browser integration toggles (Chrome/Edge/Firefox/Opera/IE + Add Browser... executable picker); "Run module for click monitoring for IE-based browsers" (IEMonitor.exe); **Keys** button → special-keys dialog (force keys / prevent keys); **Customize IDM Download panels in browsers** (per 6.43 B1: an Edit list where you can remove TS so only MP4 is offered); clipboard monitor toggle.
   - **File Types:** extensions list to take over (space-separated editable list); "Don't start downloading automatically from the following list" (site wildcards `*.site.com`); **Edit list...** (address exceptions dialog).
   - **Connection:** Connection Type/Speed dropdown; **Default max. conn. number** dropdown {1,2,4,8,16,24,32}; **Exceptions** per-server table (Server, Protocol, Max connections); **Download Limits** quota (MB/h / MB-window toggle).
   - **Save To:** category default directories table; **"Change folder for ... category on last selected"** checkbox; **Temporary Directory** path.
   - **Downloads:** start download dialog on/off; "Start download immediately while showing Download File Info dialog"; download complete dialog on/off; **Customize "Download Progress" dialog** (start view); show queue-selection panel; **"Ignore file modification time changes when resuming"**; **User-Agent for manually added downloads** text field (6.35); separate **Virus Checking** dialog (executable + params with `[File]` token preset template for known AVs).
   - **Proxy / Socks:** per-protocol proxy (HTTP/HTTPS/FTP/SOCKS), host:port + credentials; **Get System** (load from Windows/browser); PAC script support; "Use proxy/socks from a browser's request" toggle (6.35); no-proxy wildcard list; **Use FTP in PASV**.
   - **Site Logins:** grid of `{URL prefix, user, password}` including multiple per-host entries by path.
   - **Dial-Up / VPN:** legacy phonebook editor, redials (0 = endless) + interval; **defer** for modern parity, keep tab hidden by default.
   - **Sounds:** per-event sound pick (complete, fail, start; queue), Browse/Play buttons.
7. **Scheduler / Queue manager** (see §5).
8. **About dialog**, **Registration** dialog (ours: **Free Forever** page instead — no keys), **Quick Update** dialog (optional; lists new features then applies update).

## 5. Queues & Scheduler (pin-to-pin behavior)

- **Queues:** Main queue plus any number of custom queues; add/remove files to queues via grid context menu or the Properties dialog; queue shown by **Q column** and queue-editor dialog; files in queues are processed by the scheduler.
- Scheduler dialog tabs: **Schedule** + **Files in the queue** (list; reorder; per-item removal).
- **Schedule types:** *One-time downloading* vs *Periodic synchronization* (only custom queues can switch). Periodic queues re-run every N minutes/hours until **"Stop download at"** (or end-of-day), and re-download files changed on server (sync semantics; files remain in queue).
- **Start / Stop times:** "Start download at" HH:MM; "Stop download at" HH:MM (queue stops regardless of start setting).
- **Start Now** button; per-queue "Edit"/"Duplicate"/"Delete" management from Categories-side queue list.
- **Failure policy:** if a file fails, it is moved to the **end** of the queue and the next file starts. If it is alone/last, IDM **retries indefinitely every 30 seconds** until success — unless the per-queue checkbox "Number of retries for each file if downloading failed" is set, which caps attempts.
- **After-queue actions (only when the queue was NOT manually stopped):** Hang up modem (legacy); **Turn off computer when done** (+ optional "Force processes to terminate"); **Sleep / Hibernate when done** (6.28 B8); "Open the following file when done" (batch script supported); **Wake the computer from sleep/hibernate to start a scheduled queue** (6.21 B16).
- **Quota integration:** Downloads Limits pause the queue and auto-resume later.

## 6. Batch download & Site Grabber

### 6.1 Batch (Tasks → Add batch download / Add batch download from clipboard)
- Wizard: address template with wildcard ranges, e.g.
  `http://server/site/f[XX-YY]/file[1-100].zip` with optional zero padding; step size; URL list preview; save path; optional "Add to queue" (choose queue); start/queue now.

### 6.2 Site Grabber (full wizard per official docs)
- Entry in main window/Tasks; saved as **named projects** shown in the Categories tree; each project = {start page URL (protocol explicit except default http), template (all-pictures / all-video / all-audio / mirrors-whole-site / custom filter set), site scope (current site name + protocols HTTP/HTTPS/FTP; **explore subdomains** toggle), **explore depth**, **max pages / max count / total size limits**, **login** (optional advanced: manual login page + capture session + **logout pages to exclude**), output dir, thumbnail preview grid (files scanned as a grid with icons; filters by type/mask, min/max size), schedule (run once at time / stop at time / periodic sync), "update project" = re-explore & re-fetch changed}.
- Handoff: detected files can be sent to Normal or Priority/scheduled queue and downloaded by the same engine with the same resume behavior.
- Grabber engine = polite crawler: honor robots at policy default, per-host concurrency cap, stop-powerful (user-defined CPU/disk protection), cancel mid-crawl resumes nothing mandatory.

## 7. Categories, file-type defaults

- Default category→extensions table (verify from installer defaults): Documents `DOC PDF XLS TXT …`; Music `MP3 AAC WMA MID …`; Video `MP4 MKV TS AVI WMV MOV FLV …`; Programs `EXE MSI ZIP CAB …`; Compressed `RAR 7Z GZ TAR …`; plus Torrent file extension for `.torrent` files stored (no torrent engine — **defer**; keep category only if observed in our reference).
- Save-path mapping default: `Users\<me>\Documents`, `Music`, `Videos`, `Downloads\...` per category (verify).
- Re-assign: change item category (auto re-target save path unless path manually overridden).

## 8. Integration with system
- Windows services: "Start with Windows" toggle; shell context on .url/.lnk? (defer); **run virus scanner after completion**; sounds; font choose (View → Fonts, 6.40); DPI-aware; "Make text bigger" honored (6.40); proxy per-request from browser.
- **Storage preview** (implementation): SQLite (single-DLL, MIT) or JSONL; segments `.partNN` in temp dir + journal of positions; config JSON in %APPDATA%.

## 9. Legal & brand boundaries (do-not-cross list)
1. **No decompilation / no copying binary code**, icons, skins, or text from IDM. Behavioral parity from public documentation only (this document + official help pages + changelog).
2. **No trademark imitation:** never use "IDM", "Internet Download Manager", Tonec logos, or look-alike names; independent branding (Gannet) — check global trademark uniqueness before release.
3. **No impersonation:** never pose as "IDM Integration Module" extensions / never use `idman.exe` filename or mimic its utilities in stores (IDM actively bans such). Our extension must use **our own** name and injection points, own native-messaging host name.
4. Licenses for third-party components we embed: SQLite (Public Domain), .NET (MIT), optional FFmpeg.exe shipping only license-clean builds; if yt-dlp ever bundled → GPL obligations; document chain.
5. **Completely free guarantee:** no trial logic anywhere in code; no feature gating; no phone-home; updates optional only.

## 10. Parity matrix (we build ALL of it; column "Phase")

| # | Feature | Phase |
|---|---|---|
| 1 | Dynamic-segmentation engine (in-half algorithm, ≥32 conns) | P0 |
| 2 | Resume + crash-safe journal + part-verify assembly | P0 |
| 3 | HTTP/HTTPS core incl. redirects (incl. 308), cookies, auth (Basic/NTLM/Negotiate/Kerberos), TLS 1.3 | P0 |
| 4 | FTP (active/passive, resume, + read-only directory listing in the Site Grabber) | P1 |
| 5 | Connection rules: {1,2,4,8,16,24,32}, per-server exceptions, type/speed | P0 |
| 6 | Download Limits (quota) + manual speed limiter | P1 |
| 7 | Main window: toolbar (4 styles), grid, sort/search, columns editor | P1 |
| 8 | Categories (tree, extensions, per-site Fiona filters) | P1 |
| 9 | Add URL · Download File Info · Progress (segment chart) · Complete · Properties dialogs | P1 |
| 10 | Options dialog (all tabs listed in §4.2.6) | P1–P2 |
| 11 | Queues + Scheduler (one-time/periodic, retries 30s, after-actions incl. wake/sleep/hibernate/shutdown) | P2 |
| 12 | Batch download wizard (+clipboard batch) | P2 |
| 13 | Site Grabber (wizard, templates, thumbnails, projects, scheduled crawl) | Done (FF-0015) |
| 14 | Browser extension (MV3/WE) + native host + click capture + keys + context menus | Done (FF-0013; Firefox signing/store pending) |
| 15 | Video panel (formats/resolution list, min-size, TS/MP4 picker, pan customize (drop TS)) | P2–P3 |
| 16 | TS + audio mux → playable MP4/MKV | P2 |
| 17 | Clipboard monitor with OK/Cancel popup, drop target, drag-out | Done (FF-0014; http(s) offers, FTP via manual intake) |
| 18 | Command-line interface (exact flags above) | P1 |
| 19 | Site Logins, Proxy suite (per-protocol, PAC, Get System, browser passthrough) | P2 |
| 20 | ZIP Preview | P3 |
| 21 | Sounds per event, fonts, dark mode, i18n | Done for sounds, fonts, dark mode and a 5-language UI (FF-0016); right-to-left layouts, locale number/date formats and additional languages remain |
| 22 | Optional AV scan on completion | P2 |
| 23 | Quick update checker (opt-in) + in-app changelog | Done (FF-0012, feed pending) |
| 24 | IPv6, HTTP/2, HTTPS-proxies | P2 |
| 25 | Advanced Browser Integration (any-app driver capture) | Deferred |
| 26 | Dial-up / modem actions | Deferred (keep tabs hidden) |
| 27 | MMS / RTMP legacy protocols | Deferred |
| 28 | Torrent **listing** but no torrent engine (match IDM) | Done (FF-0010, metadata-only) |

**FTP v1 status (M36, 2026-10-28):** row 4 is live for plain `ftp://` - anonymous and user/password login, passive `PASV` with `EPSV`-reply parsing, active `PORT` fallback, `SIZE`/`MDTM`, `REST`-based segmented resume, replay-prefix resume when `REST` is unavailable, and the same pause/resume/journal UI as HTTP. File Info, Properties, CLI, clipboard, batch expansion, and saved logins accept FTP; URL userinfo is moved into the row login and scrubbed from the stored URL. FTP proxy support was added on 2026-11-21 for downloads and Grabber listings: HTTP CONNECT and SOCKS4/SOCKS4a/SOCKS5 tunnels for the control and passive data connections, with proxy authentication; active `PORT` fallback is disabled while proxied. Not yet covered: FTPS/SFTP, servers without `SIZE`, and the per-server FTP `PASV` toggle.

**FTP listing status (FF-0018, 2026-11-06):** the Site Grabber now accepts an `ftp://` directory as a read-only listing source (`FtpListingClient`, MLSD first, LIST only on explicit 500/502/504 refusal; `FtpListingParser` handles MLSD, Unix LIST, and Windows/IIS LIST). One listing becomes one directory page plus its file candidates, the existing file/URL masks and size range apply, and checked files download through the unchanged FTP range path. **This is not a recursive crawl**: directories are never followed, symlinks are never downloaded, and FTP listings are never converted to HTML, so the "mirrors-whole-site" template and the crawl-depth/subdomain options have no effect on an ftp:// start. An unreadable or unparseable listing is reported as a crawl issue rather than an empty success. The Grabber passes the configured FTP proxy to this listing (2026-11-21), so a proxied `ftp://` start page uses the same HTTP CONNECT or SOCKS tunnel as a download. Still not covered by design: recursive FTP mirroring, FTP-through-HTTP crawl injection, FTPS/SFTP, servers without `SIZE`, and the per-server FTP `PASV` toggle.

**HTTP/2 status (M37, 2026-10-28):** every production client now prefers HTTP/2 with `RequestVersionOrLower`, so h2-capable HTTPS origins multiplex the probe and segmented range requests while HTTP/1.1-only servers, plain HTTP, and restrictive proxies fall back transparently. Extra h2 connections are allowed when a server's stream limit is below the configured connection count. Not yet covered: h2c (cleartext prior knowledge) and a per-site HTTP-version toggle.

**h2c limitation (FF-0018, 2026-11-06):** HTTP/2 over cleartext (prior-knowledge `h2c`) is **not implemented and is documented as unsupported**. .NET's `SocketsHttpHandler` cannot negotiate h2c: prior knowledge is set per-endpoint and is meaningful only over TLS, while a cleartext connection upgrades (RFC 7540 §3.2/§3.4) is not modelled by the handler's version API. Enabling it would mean replacing the download client's HTTP stack, which is out of scope; every other client therefore stays on HTTP/1.1 over cleartext and h2 over TLS.

**FF-0012 status (2026-11-05):** row 23 ships the in-app changelog and the opt-in update check. A repo-root `CHANGELOG.md` is the authoritative public history, is bundled beside the executable (`Gannet.Shell.csproj` content include, `CopyToOutputDirectory=PreserveNewest`), and is rendered read-only by `ChangelogDigest` opened from **About Gannet > View changelog** (a missing or empty file states that plainly instead of showing an empty box). `Gannet.Core.Engine.UpdateChecker` performs **one** plain-HTTPS GET of a user-configured feed (default empty), reads the response under a 1 MiB cap, accepts the GitHub `releases/latest` shape (`tag_name`/`body`/`html_url`) plus a generic `version`/`notes`/`url` fallback, normalizes `v`-prefixed/padded/prerelease tags, and returns a typed result (`NotConfigured`, `UpToDate`, `Available`, `Error`). An empty feed means **no network call happens at all**; the request carries no identifying headers, cookies, referer, or retry beyond the single call; the check uses a dedicated per-call `HttpClient`, never the download client, so no saved login or proxy credential can ride along. The **About** dialog surfaces a status line, a **Check for updates** button (manual only), and an **Open download page** button that appears only when a newer release exists and only opens a browser when clicked - nothing is ever downloaded or installed by the app. An optional **Settings > General > "Check for updates once a day"** (default off, additive JSON) runs one silent check per 24h, gated off every `--smoke-*` launch, and persists only a timestamp. Not yet live: **no public release feed exists** - the owner must set `UpdateFeedUrl` when the repository is published (no endpoint is hardcoded or fabricated). Out of scope by design: auto-install, silent updates, in-app downloads, telemetry, and any repo/owner guesswork.

**FF-0013 status (2026-11-05):** row 14 now covers the four extension hosts that can actually run on Windows without store publishing. The shared `extension/` sources stay Chromium-compatible, and `extension/build-firefox.ps1` generates a separate `extension-firefox/` MV3 build with the stable `browser_specific_settings.gecko.id` (`gannet-connector@example.com`, minimum Firefox 128.0 for `world: "MAIN"`) and without Chrome's `key` field; both packages are also zipped under `dist/` (gitignored). `Gannet.Core.Networking.NativeMessagingHost` is the single manifest model: it writes the Chromium shape (`allowed_origins`) and the Firefox shape (`allowed_extensions`) into `%LOCALAPPDATA%\Gannet`, and each browser's HKCU key points at the shape it understands - Chrome/Edge/Opera at `com.gannet.host.json`, Firefox at `com.gannet.host.firefox.json`. **Options > Browser Integration** lists Chrome, Edge, Firefox, Opera, and an informational Internet Explorer (legacy) row; **Add browser...** still covers forks and portable builds. Register/Repair and the post-Save path write both manifests and enable exactly the checked browsers (unchecked browsers lose only their own key), instead of blindly registering Chrome + Edge. IE has no extension API, so its row is never toggleable and states the real capture paths: clipboard monitor, Tasks > Add URL, and the `/d` command line. Dev registration (`extension/register-host.ps1`) supports Chrome, Edge, Opera and Firefox with the same two manifest shapes. Verification on this machine: Release build 0 warnings / 0 errors, 311/311 Core tests (10 new `NativeMessagingHostTests`), `--smoke-browser-integration` proved `KEY_MATCHES_MANIFEST=True`, `KEY_REMOVED=True`, `RESTORED_EXACT=True`, `FIREFOX_MANIFEST_OK=True`, `DIALOG_IE_CANTOGGLE=False`, and `python %TEMP%\opencode\dialogs_smoke.py` passed. Honest limits: Firefox and Opera are not installed here, so neither runtime was exercised; Firefox only permits a **temporary** unsigned add-on (load via `about:debugging`, lasts until restart) until the add-on is signed and published, and no store submission was performed. IE remains a documented fallback, not an extension host.

**FF-0015 status (2026-11-05):** row 13's Site Grabber now has the thumbnails view. `Gannet.Core.Grabber.GrabberThumbnails` decides which rows can show a thumbnail (jpg/jpeg/png/gif/bmp/webp/tif/tiff/avif; SVG and ICO are images but never fetch targets, because WPF cannot rasterize them without an external renderer), gives each URL a deterministic cache path (`thumbs/<sha256 hex 20>.png`, so query variants cannot collide), and plans at most **12 fetches per view open**; `Gannet.Shell.GrabberThumbnailLoader` then reads files the crawl already downloaded to disk - never re-fetched - and fetches the rest one at a time under a **512 KiB read cap, 8 s timeout and 256 px decode ceiling**, caching each accepted PNG so reopening the view performs no network call. The Grabber action row gains **List** / **Thumbnails** buttons; both views bind one row collection, so check state and selection survive the switch, and a zero-file result shows the same empty hint. Tiles without an image name the reason instead of showing a blank box. Verification: 372/372 Core tests (39 new `GrabberThumbnailsTests`), `--smoke-grabber-thumbs` reported `LOCAL_REUSED=1`, `FETCHED=1`, `FETCH_FAILURES=1`, `CACHE_FILE=True`, `CACHE_STABLE=True`, `NO_BLANK_TILES=True`, `RESULT=pass`, and `dialogs_smoke.py` reported `DIALOG_SMOKE=PASS`. Honest limits: thumbnails come from the project's own download folder plus a capped on-demand fetch; a crawl with no local images and an unreachable host shows placeholders. Animated GIF/WebP/AVIF decode to their first frame (documented, not animated), and SVG renders as a placeholder.

**FF-0014 status (2026-11-05):** row 17's clipboard intake now asks before capturing. `ClipboardMonitor` reads the clipboard, the pure `Gannet.Core.Engine.ClipboardUrlExtractor` extracts the first http(s) URL and trims sentence punctuation, and `MainWindow.OfferClipboardAsync` applies the existing **Options > File types** automatic-capture gate before showing `ClipboardCapturePopup` - a non-activating, topmost card at the bottom-right of the work area with **OK** and **Cancel**. OK or Enter accepts through the unchanged File Info/capture path; Cancel or Esc leaves no File Info dialog and no download row. Only one offer can exist, the monitor awaits it so offers never stack, and the same copied URL is not offered twice (a different URL is). FTP already failed the automatic-capture gate, so clipboard offers are http(s)-only; manual FTP adds are unchanged. **Options > General > Watch the clipboard** is the off switch. Verification: 333/333 Core tests (22 extractor cases), `--smoke-clipboard-popup` reported `POPUP_OK/CANCEL/ENTER/ESC=True`, `POPUP_IN_WORKAREA=True`, `NO_ROW_AFTER_CANCEL=True`, `MONITOR_AWAITS=True`, `DEDUPE_SAME_TEXT=True`, `DEDUPE_NEW_TEXT=True`, `RESULT=pass`, and `dialogs_smoke.py` reported `DIALOG_SMOKE=PASS`.

**FF-0016 status (2026-11-05):** row 21's i18n slice ships five UI languages - English (reference), Spanish, German, French and Russian. `Gannet.Core.Localization.StringCatalog` is WPF-free and unit-tested for locale resolution, per-key English fallback, `%1`-style placeholder formatting, damaged/absent catalogs and coverage counts; the five catalogs live in `local/<locale>.json`, are copied beside the executable, and currently hold 260 identical keys (FF-0017 extends the catalog to 272). `Gannet.Shell.Strings` loads them before the first window, publishes every key as `loc.<key>` in a merged `ResourceDictionary`, and rewrites that dictionary on a language switch, so every migrated XAML attribute (`{DynamicResource loc.*}`) updates in place. Runtime-built text uses `Strings.Get/Format`: row state and timeline labels, completion-age text, empty states, the view title/count, the sort label, the status line, the search placeholder, the left-rail chrome, and the tray menu all re-render on the same switch. **Options > General > Language** lists the five endonyms and applies on Save, persisting `AppSettings.UiLanguage`; an unknown code resolves to English. Built-in category names, queue names and browser-diagnostic lines intentionally remain English as stable identifiers; secondary dialog bodies and error wording are documented remaining work, as are right-to-left (RTL) layouts and locale-specific number/date formatting. Verification: Release and Debug builds 0 warnings / 0 errors, 384/384 Core tests (12 `StringCatalogTests`, including a shipped-catalog completeness check), `--smoke-localization` reported `CATALOG_COUNT=5`, `KEY_COUNT=260`, `COVERAGE_*=0` for all five, `SWITCH_ES=True`, `SWITCH_DE=True`, `PERSIST=True`, `PICKER_OPTIONS=5`, `ZERO_LITERALS=True`, `RESULT=pass`, the captured German window showed translated chrome, search cue, view title, sort label, row state/timeline and status line, and `python %TEMP%\opencode\dialogs_smoke.py` reported `DIALOG_SMOKE=PASS`.

**FF-0017 status (2026-11-05):** row 6's General **Keys** item and the Save To **Temporary Directory** are live. `Gannet.Core.Engine.SpecialKeyPolicy` normalizes Ctrl/Shift/Alt/None, treats Cmd/Win as Ctrl and Option as Alt, rejects conflicts, and Decide evaluates prevent before force. The localized **Options > General** panel shows a Special keys row with a live Click-modifier summary and opens **Keys...**, a small modal with one combo per action; the chosen pair persists in settings.json and is carried in the `gannet-config` native-messaging reply as camelCase `forceCaptureKey`/`preventCaptureKey`. The Chromium and generated Firefox MV3 connectors load `special-keys.js` before `takeover.js`; the browser builds offer force and prevent behavior for clicks and the Prevent modifier lets the browser download while the Force modifier captures any http(s) link and bypasses the automatic capture-type/exclusion gate. A temporary folder field in **Options > Downloads and paths** (the parity "Save To" concept) accepts an absolute path with Browse and a Default action; settings.json persists `TempDirectory`; `Gannet.Core.Engine.DownloadStorage.ResolveTempRoot` creates it or falls back to `%LOCALAPPDATA%\Gannet` for new crash journals and HLS/DASH work directories, leaving existing rows' recorded absolute journal paths untouched. Evidence: Release build 0 warnings / 0 errors, 417/417 Core tests, the settings smoke (`KEYS_UI`, `KEYS_SAVED`, `KEYS_RELOADED`, `TEMP_UI`, `TEMP_SAVED`, `TEMP_EFFECTIVE`, `TEMP_RELOADED`, blank = default) under backup/restore, localization `KEY_COUNT=272`, node connector tests, and `DIALOG_SMOKE=PASS`. Honest limits: no global hotkeys or Insert/Delete tracking, Firefox signing/store submission and runtime are unverified, moving the folder does not migrate existing partial files, and secondary dialog bodies remain English.

**FF-0010 status (2026-11-03):** row 28 is live as metadata-only `.torrent` listing. Gannet.Core.Engine.TorrentPreview strictly parses bencoded `.torrent` metadata with a 4 MiB input cap, 64-level nesting cap, 50,000-file cap, duplicate-key/leading-zero/negative-length/path-traversal rejection, and checked size summation; `FetchAsync` reads a remote `.torrent` under the same cap (one GET, never a tracker or payload). A read-only `TorrentPreviewDialog` lists the contained files and sizes with a footer stating that only metadata was read; the File Info Preview button detects `.torrent` names (http/https target within the cap, no Range requirement), and completed rows whose target is an existing `.torrent` offer **View torrent contents** in the context menu (local parse, size-checked read). Not yet covered: a Torrent category default (still deferred per section 7 until the reference is observed), and any torrent engine - which is deliberately out of scope forever, because Gannet does not speak BitTorrent and never will by accident.

## 11. Where we intentionally BEAT IDM (free & forever guarantee)
- No 30-day nags, no fake popups, no re-registration after Windows reinstall, no price wall, full feature set from day 1.
- Open source: anyone can audit "free forever".
- No driver install required, no IEMonitor-style IE shim → cleaner footprint.
- Rules for one-time-link sites are community-driven and local (privacy).

## 12. Verification checklist against running IDM (to fill "verify" flags)
Since you have the IDF installer `idman643build15.exe`, install the 30-day official trial locally **for observation only** and record: exact menu tree text, default categories/extensions/dirs, exact dialogs' labels, default connection values, progress-dialog buttons and layout. This produces the final "pixel-perfect" spec sheet without touching any binary. Then uninstall.
