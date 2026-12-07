# Gannet — Architecture & Features

> **Purpose.** A single, self-contained reference for what Gannet is, how it is
> built, and what it does. This document is a *consolidation* of the more
> detailed, authoritative sources listed in [§13 References](#13-references);
> where they disagree, those sources win.
>
> **Status:** living document. Last consolidated 2026-11-23.

---

## 1. Product at a glance

Gannet is a **free, open-source Internet Download Manager for Windows** with
IDM-style behaviour plus a large torrent/BitTorrent feature set. It is a
single, shared, long-lived application (not one process per download), with:

- **Two interface modes.** `Normal` (HTTP/FTP/media/downloads) and `Torrent`
  (BitTorrent/magnet/seeding). Mode is a pure, persisted policy
  (`Gannet.Core.Ui.UiModePolicy`); it changes which surfaces are visible, never
  engine/queue/caps behaviour. `Normal` is the default.
- **One protocol-neutral segmented engine** for ordinary downloads and
  **one shared application-owned aria2 engine** for torrents.
- **Deep browser integration** (Chromium MV3 + Firefox extension, native
  messaging host, cookie/UA/Referer handoff, media-panel DASH/HLS capture).
- **GPL-3.0**, free forever. No trial timers, no nag screens, no license checks,
  no telemetry, no adware bundling. Installer + portable ZIP + source.

---

## 2. Technology stack & solution layout

### 2.1 Stack

| Concern | Choice |
|---|---|
| Language / runtime | C# 14 / .NET 10 (`net10.0`, `net10.0-windows`) |
| Desktop UI | WPF (XAML + MVVM-ish code-behind), Win32 integration |
| HTTP | `SocketsHttpHandler`, HTTP/2 preferred with HTTP/1.1 fallback, TLS 1.3 |
| Torrent engine | Bundled **aria2** driven over loopback JSON-RPC + WebSocket notifications |
| Streaming | DASH/HLS manifest parsing, segment probing & muxing; optional `yt-dlp` |
| Persistence | JSON stores (`settings.json`, `downloads.json`, journals) + SQLite WAL event journal |
| Security | DPAPI for secrets at rest, loopback-only RPC with per-session secret |
| Tests | xUnit (Core), harness/loopback servers, scripted runtime "smoke" suites |
| Packaging | WiX-style `SetupGannet.exe` installer + portable output |
| i18n | Five locale catalogs (`en`, `es`, `de`, `fr`, `ru`) |

### 2.2 Projects (`Gannet.sln`)

| Project | Target | Type | Role |
|---|---|---|---|
| `Gannet.Core` | `net10.0` | library | Engine, models, policies, persistence, protocols, torrent logic |
| `Gannet.Core.Tests` | `net10.0` | tests | Unit + integration tests (loopback HTTP/FTP servers, crash-kill harness) |
| `Gannet.Harness` | `net10.0` | exe | Test servers & child-process crash/resume harness |
| `Gannet.Shell` | `net10.0-windows10.0.19041.0` | WinExe | WPF application — main window, dialogs, services, tray |
| `Gannet.Host` | `net10.0` | exe | Native messaging host (browser extension ↔ app bridge) |
| `Gannet.Installer` | `net10.0-windows` | WinExe | Installer / setup authoring |
| `Gannet.Installer.Tests` | `net10.0-windows` | tests | Installer smoke/assertion tests |

> Note: the CLI contract is **not a separate project** — it is implemented by
> `Gannet.Core.CommandLine.IdmCliArgs` and dispatched in `App.OnStartup`, so the
> single Shell binary accepts IDM-style `/d`, `/s`, `/a`, `/h`, `/n`, `/q`, `/f`, `/p`.

### 2.3 Dependency graph

```mermaid
graph TD
    Shell[Gannet.Shell (WPF app)] --> Core[Gannet.Core]
    Host[Gannet.Host (native msg host)] --> Core
    Harness[Gannet.Harness (test servers)] --> Core
    CoreTests[Gannet.Core.Tests] --> Core
    CoreTests --> Harness
    InstallerTests[Gannet.Installer.Tests] --> Installer[Gannet.Installer]
    Ext[Browser extension JS] <-->|native messaging stdio| Host
    Host <-->|loopback| Shell
    Shell -->|JSON-RPC + WS| Aria2[(aria2 engine)]
```

---

## 3. Architecture overview

### 3.1 Layers

```mermaid
graph TB
    subgraph Presentation["Presentation — Gannet.Shell (WPF)"]
        MW[MainWindow / grid / dialogs]
        SVC[Shell services: DownloadManager, CaptureService,<br/>QueueService, QueueScheduler, TrayIcon, Sound, Toast]
    end
    subgraph Integration["Integration"]
        EXT[Browser extension]
        HOST[Gannet.Host]
    end
    subgraph Domain["Domain / Engine — Gannet.Core"]
        ENG[Download engine]
        TOR[Torrent subsystems]
        POL[Policies: caps, scheduler, rules, watchdog, etc.]
        STORE[Settings / stores / journal]
    end
    MW --> SVC --> ENG
    MW --> SVC --> TOR
    SVC --> POL
    EXT <--> HOST --> SVC
    ENG --> STORE
    TOR --> STORE
```

### 3.2 Design principles (from the ADR log)

1. **Shared state, not process-per-download** — global limits, DHT, queues and
   "Live" apply scopes are real only with one process (ADR-001).
2. **Structured RPC, never shell strings** — loopback-only JSON-RPC with a
   random per-session secret; notifications arrive over WebSocket (ADR-002/004).
3. **Honest boundaries** — torrent metadata probes download metadata only;
   payload starts after explicit file selection (ADR-003); piece-boundary bleed
   on partial `select-file` is disclosed, not hidden (ADR-006/009).
4. **Infohash-anchored restore** — session restore keys on infohash with
   `--input-file` + `--pause=true`, never on filename (ADR-005).
5. **Pure, testable policies** — most behaviour lives in side-effect-free
   evaluators/policies in Core (e.g. `ResumeGuard`, `QuotaResumePolicy`,
   `SpecialKeyPolicy`, `UiModePolicy`, `CapResolver`, `BrakeEvaluator`), which
   are heavily unit-tested.

---

## 4. Download engine (`Gannet.Core.Engine`)

### 4.1 Segmented HTTP(S) engine

- **`SegmentedDownloader`** — probe (`HEAD` / range `GET`), plan segments
  (`Segmentation`, 1 MiB minimum slice), run parallel per-worker range downloads,
  no-Range fallback, and write-through to `FileStream`.
- **`IFileRangeSource` / `FileRangeSource`** — protocol-neutral byte-range
  abstraction. `HttpFileRangeSource` validates `Content-Range`;
  `MultiMirrorFileRangeSource` supports mirrors; FTP has its own implementation.
- **Resume & crash safety** — JSON **crash journal** under
  `%LOCALAPPDATA%\Gannet\journal` with atomic replace and ~15 s flush cadence;
  journal `written` can never exceed bytes on disk. `ResumeGuard` decides
  Continue vs Restart using size/ETag/Last-Modified and range-support changes
  (option `IgnoreModificationTimeOnResume`).
- **Throughput & limits** — `RateLimiter`, dynamic idle-split, per-download
  connection count, hourly-quota auto-pause, and quota day-roll policy
  (`QuotaResumePolicy`) that respects manual pauses and browser-confirmation holds.
- **HTTP/2 policy** (`HttpProtocol`) — `DefaultRequestVersion = 2.0`,
  `RequestVersionOrLower`, `EnableMultipleHttp2Connections`; graceful HTTP/1.1
  and proxy fallback, no h2c.
- **Validation** — `DownloadResponseValidator`, `DestinationGuard`,
  `IsolationGuard`, `FileAccessRetry`, `CompletionOutbox`, `CompletionActionPolicy`.

### 4.2 Streaming, media & extraction

- **DASH/HLS** — `DashManifest`, `HlsPlaylist`, `DashDownloader`,
  `HlsDownloader`, `DashMuxer`, `TextTrackDownloader`, `StreamWorkStore`.
- **Accurate sizing** — `SegmentSizeProbe` measures real segment bytes (HEAD,
  then 1-byte `Range` + `Content-Range` fallback; stratified sampling for long
  tracks) so the panel and the queue total match the file actually written.
- **Interactive Variant Picker (F13)** — pre-download audio/subtitle selection
  from read-only metadata; **Direct Audio Track Extraction (F14)** reuses the
  audio-only path; **Live Stream DVR Recorder (F15)** is a bounded one-shot HLS
  playlist snapshot (no rolling DVR, no live DASH).
- **`yt-dlp`** integration for site extraction, using captured browser cookies.

### 4.3 Other protocols & resolvers

- **FTP** (`FtpProtocol`, `FtpProxy`, `FtpListing`, `FtpListingParser`) — passive
  PASV with active PORT fallback, anonymous/auth login, `SIZE`/`MDTM`, REST-based
  ranges, no-REST prefix replay, and HTTP CONNECT / SOCKS4/4a/5 tunneling.
  `.torrent`-style FTP start is a **read-only directory listing**, not a crawl.
- **Resolvers** — `DownloadResolver`, `CloudStorageResolver`, `IpfsGatewayResolver`,
  `MetalinkResolver`, `MagnetLink`, `MagnetMetadataProbe`, `ClipboardUrlExtractor`.
- **Preview/inspection** — `ZipPreview` (HTTP(S)-only), `TarPreview`,
  `TorrentPreview` (strict bencode metadata reader, never executes or contacts trackers).

### 4.4 Supporting services

- `DownloadStorage`, `StreamingUrlHelper`, `SpecialKeyPolicy`,
  `StartupRegistrationService`, `UpdateChecker` (opt-in, one plain HTTPS GET,
  no headers/cookies/telemetry), `TorrentPreview`, `UploadMetadata` handling.

---

## 5. Torrent engine (aria2)

Gannet drives a **single shared aria2** process (`SharedAria2Engine` in Shell,
`Aria2Engine` in Core) via loopback JSON-RPC, with `Aria2EngineNotifications`
over WebSocket and a single listener enforced by `TorrentEngineCoordinator`.

### 5.1 Core torrent mechanics

- **Jobs & identity** — `Aria2Engine`, `TorrentJobOptionsSnapshot`,
  `TorrentLaneManager`, `TorrentDescriptorStore`, `MagnetMetadataProbe`
  (metadata-only jobs keyed by normalized infohash), `TorrentPayloadGuard`,
  `TorrentPreflight`, `TorrentOptionBuilder`, `TorrentEffectiveTiers`.
- **Lifecycle & restore** — `--save-session` + `--input-file` +
  `--pause=true`; `SessionSanitizer`, `OrphanedAria2Scanner`,
  `EngineOrphanCleanup`, `EngineProcessTrust`, `TorrentEngineRestartDetector`.
- **Selection & safety** — `BitTorrentDownloader`, `TorrentSelectionSummaryHelper`,
  `TorrentUnselectedFileGuard` (`bt-remove-unselected-file` off by default,
  per-torrent only), `TorrentSeedExistingService` (hash-verify before seeding).
- **Trackers & swarm** — `TorrentTrackers`, `TorrentPublicTrackers`,
  `TorrentTrackerFileImporter`, `TorrentPeerInspector`,
  `TorrentStallClassifier`, `TorrentSpeedScheduleController`.

### 5.2 Torrent feature subsystems (Core folders)

| Subsystem | Folder / key types | What it does |
|---|---|---|
| **Effective caps resolver** | `Caps/` — `CapResolver`, `CapReconciler`, contributor providers | One resolved limit from user, profiles, scheduler, rules, watchdog, swarm balance, etc. |
| **Overrides** | `Overrides/` — `OverrideStore`, `OverrideApplier`, `LineageResolver` | Per-torrent option overrides with locked-option guards and drift detection |
| **Smart Scheduler (F19)** | `Schedules/` (one merged module) | Time-window caps; persisted schedule with wake timers; queue runs, periodic sync and power actions |
| **Rules (F18)** | `Rules/` | Snapshot-based rule evaluation |
| **Resource Protection / Watchdog (F25)** | `Watchdog/` — `BrakeEvaluator`, `WatchdogService` | SOFT emergency-brake cap contributor |
| **Swarm Balance (F4)** | `Balance/` — `BalanceEvaluator`, `BalanceService` | Gannet-derived seed/upload balance (no peer-level control) |
| **Health Score & Swarm Analytics (F12)** | `Health/` | Narrow-key diagnostics (bitfield analytics deferred) |
| **Bitfield Tiers & Piece Priority (F6)** | `PiecePriority/` | Head/tail streaming piece prioritization |
| **Self-Healing Swarm & DHT Recovery (F2)** | `SwarmRecovery/` | Stall heuristic + additive tracker/PEX/LSD recovery |
| **VPN Guard (F23)** | `VpnGuard/` | Engine-restart adapter binding + event-driven pause (no 200 ms kill-switch) |
| **AV Scanner (F24)** | `Scanner/` | Post-completion scan + MOVE quarantine + restore |
| **Doctor & casebook (F1)** | `Doctor/`, `Casebook/` — `DoctorEvaluator`, `DiagnosisRanker`, `Aria2ErrorCodeCasebook` | Health diagnosis and ranked, actionable cards |
| **Linter (F10)** | `Linter/` | Configuration validation |
| **Configuration profiles (F9)** | `Settings/Profile*.cs` | Import/export, validation, switching, cascades |
| **Settings Live apply (F7)** | `Settings/GlobalApplier`, `BatchApplyService` | Global apply paths with hysteresis/restart routing |
| **Observer** | `Observer/` — `TorrentObserver`, `TorrentLogTap`, state-transition engine | Poll/lifecycle observation and logging |
| **Site Grabber (F22)** | `Grabber/`, `GrabberUi/` — `GrabberCrawler`, `FtpListingCrawl` | Bounded recursive HTTP crawl + read-only FTP listing |
| **DVR / Variant / Audio** | `DvrRecorder/`, `VariantPicker/`, `AudioExtract/` | F15 / F13 / F14 foundation slices |

---

## 6. Browser integration & capture

### 6.1 Components

- **Extension** (`extension/`) — one codebase builds **Chromium MV3**
  (Chrome/Edge/Opera/Brave) and Firefox packages (`build-firefox.ps1`). Scripts:
  `background.js` (connector, currently ~0.5.6), `takeover.js` (trusted-click
  interception), `media.js` (DASH/HLS variant panel), `media-policy.js`,
  `special-keys.js`, `yt_main.js`.
- **Native host** (`Gannet.Host`) — stdio JSON bridge (`com.gannet.host.json`),
  answers `gannet-config` (file types / special keys), `gannet-measure`, forwards
  captures and cookies to the Shell.
- **Shell capture** — `CaptureService`, `BrowserCookieStore`, `BrowserIntegration`,
  `ClipboardMonitor`, `DropTargetWindow`.

### 6.2 Behaviours & hardening

- **Cookie / UA / Referer handoff** — 30 s cookie cache, host/shell sanitization,
  per-row `CookieContainer` and cache-key isolation, yt-dlp cookie file.
- **File-type policy** — `CaptureRuleSet` (Core): extension/MIME allow-list,
  excluded sites and address fragments/wildcards; explicit gestures (Ctrl force,
  context menu, media panel, manual Add URL, drag-drop, CLI) bypass the gate.
- **Replay/exfiltration guards** — `handledDownloadIds` persisted,
  `in_progress` + time-window checks, source labelling (`browser`/`action`/
  `link`/`panel`) with stale (>120 s) rejection and burst suppression, logged to
  `capture-guard.log`.
- **Media size measurement** — panel asks host to run `SegmentSizeProbe` (10 min
  cache, bounded concurrency/budget) so rows show a measured `≈ size`, not an
  upper bound.
- **Special keys** — `SpecialKeyPolicy`; Ctrl = force capture, Alt = let browser
  handle (configurable in Options → Keys). Native OS toast is *not* possible from
  the webext; in-app toasts are used instead.

---

## 7. User interface (`Gannet.Shell`)

- **Main window** — downloads grid (File / Size / Progress / Speed / Connections /
  Status / Category), category rail, search/filter/sort, Pause/Resume/Cancel/
  Remove, queue tree, per-row context actions, drag-and-drop.
- **Modes & tools** — `Normal | Torrent` switch; **Torrent tools page** with all
  ~26 panels grouped into Diagnose / Seeding & peers / Automation / Find & fix /
  Configuration / Utilities, with search, count badge, and a single-instance
  "one window per tool" registry keyed by tool + torrent.
- **Dialogs (selected)** — Add URL / File Info (with Zip/Torrent preview),
  Properties, Proxy profiles, Site logins, Duplicate link, Batch wizard,
  Complete/Progress dialogs, Options/Settings (General, Downloads & paths,
  File types, Connection, Proxy, Sounds), Scheduler, Grabber wizard, torrent
  inspector/overrides/recovery, About + changelog.
- **Cross-cutting UI** — five-locale `StringCatalog`/`Strings` with live switch;
  themes (`ThemeManager`); sounds (`SoundService`, seven events); in-app toasts
  with per-event preferences; real-time speed graph + progress bars (F26);
  adaptive responsive toolbar (F17); tray icon, clipboard popup, startup
  registration, single-instance mutex + pipe activation.

---

## 8. Data & persistence

| Store | Location / format | Purpose |
|---|---|---|
| `settings.json` | `%LOCALAPPDATA%\Gannet` | App settings, profiles, proxy profiles, capture rules, scheduler, sound, UI mode |
| `downloads.json` (+ `.bak`) | same | Download rows; guarded against empty-overwrite loss; atomic temp+replace |
| Journal files | `journal` / configured temp dir | Per-download crash/resume journal (atomic replace) |
| `sessions\` | `%LOCALAPPDATA%\Gannet\sessions` | aria2 `--save-session` for infohash-anchored restore |
| SQLite WAL event journal | Core (`Microsoft.Data.Sqlite`) | Append-only event/outbox journal |
| Logs | same root | `store-audit.log`, `capture-guard.log`, `cli-errors.log`, `*.log` |
| `local/<locale>.json` | beside exe | Localization catalogs (shipped) |
| `CHANGELOG.md` | beside exe | In-app public history |

Secrets (site logins/proxy credentials) are protected with DPAPI at rest;
legacy plaintext limitation is documented and being replaced incrementally.

---

## 9. Cross-cutting concerns

- **Settings & profiles (F7/F9)** — additive JSON schema so older settings load
  unchanged; global "Live" apply paths, validation, import/export (redacted).
- **Cap resolution (F11 area / 0.81)** — single resolver reconciling all
  contributors with priority classes and reason sanitization.
- **Security & privacy** — loopback-only RPC with per-session secret and
  redaction; no telemetry; fail-closed CLI (`IdmCliArgs` writes `cli-errors.log`
  and exits 2 before opening any window); strict bencode/torrent caps; AV scan
  quarantine; update checker sends no identifying headers.
- **Localization (FF-0016)** — 5 catalogs, per-key English fallback, live
  resource rewrite. Known gap: RTL layouts and secondary-dialog bodies remain English.
- **Verification culture** — pure policies + xUnit, loopback/in-process servers,
  child-process crash-kill harness, scripted runtime smokes, and a FeatureForge
  lifecycle (discover → requirements → design → plan → baseline → slices →
  verification → audit → close) with evidence under `.featureforge/evidence/`.

---

## 10. Feature catalog

### 10.1 Downloads (Normal mode)

| Feature | Notes |
|---|---|
| Segmented multi-connection download | Dynamic idle-split, 1 MiB min slice, HTTP/2 preferred |
| Pause / Resume / Cancel / Redownload | Separate Cancel state; crash-safe resume journal |
| No-Range fallback & mirrors | Single-segment path; multi-mirror range source |
| Resume validation (`ResumeGuard`) | Size/ETag/Last-Modified; mtime-ignore option |
| Categories & organization | Extension taxonomy, custom categories, auto-file organization |
| Queue system | FIFO gate, named queues, per-queue scheduler, start/stop, retries |
| Idle & daily scheduler | Paused-only auto-start; persisted last-trigger guard |
| Hourly quota + auto-pause | Day-roll resume that respects manual pauses/holds |
| Proxy profiles | HTTP/SOCKS4/4a/5, credentials, per-row stamp-on-add |
| Site logins / auth | Per-row auth, saved-login store (DPAPI direction) |
| Duplicate-link policy | Ask / Overwrite / Rename / Skip |
| Manual User-Agent | Configurable, per-row stamping, browser UA preferred |
| FTP | Auth, passive/active, proxy tunneling, read-only directory listing |
| Batch / import / watch folder | Batch wizard, URL import, `.torrent` watch folder (F18 namespace B) |
| CLI (`/d /s /a /h /n /q /f /p`) | Strict, fail-closed IDM-compatible contract |
| Zip / Tar / Torrent preview | Read-only inspection before download |
| Completion dialog & actions | Open file/folder, sound, AV scan, queue after-actions |
| Update checker & in-app changelog | Opt-in weekly check, manual check, About → changelog |

### 10.2 Media & streaming

| Feature | Notes |
|---|---|
| DASH/HLS download | Manifest parse, segment download, muxing, text tracks |
| Interactive Variant Picker (F13) | Pre-download audio/subtitle selection |
| Direct Audio Track Extraction (F14) | Audio-only shortcut |
| Live Stream DVR Recorder (F15) | One-shot HLS playlist snapshot |
| Real segment-size measurement | Panel `≈ size` matches written bytes |
| `yt-dlp` integration | Browser cookie handoff |
| Cloud / IPFS / Metalink resolvers | Gateway and metadata resolution |

### 10.3 Torrents (Torrent mode)

| Feature | ID | Notes |
|---|---|---|
| Shared aria2 engine | — | One DHT node/port/queue, JSON-RPC + WS notifications |
| Magnet metadata probe | F3 | Metadata-only, infohash-keyed cache |
| File selection on payload start | — | `select-file`, boundary-bleed disclosed |
| Seeding / intelligent seeding | F21 | Seeding lifecycle, speed schedule |
| Smart Scheduler | F19 | Time-window caps + wake |
| Rules engine | F18 | Snapshot foundation |
| Per-torrent overrides | F8 | Locked-option guards, drift detection |
| Configuration profiles | F9 | Import/export, validation, cascade |
| Effective caps resolver | — | Reconciles all contributors |
| Resource Protection / Watchdog | F25 | SOFT emergency brake |
| Swarm Balance Controller | F4 | Seed/upload balance |
| Health Score & Swarm Analytics | F12 | Narrow-key diagnostics |
| Bitfield Tiers & Piece Priority | F6 | Head/tail streaming priority |
| Self-Healing Swarm & DHT Recovery | F2 | Stall heuristic, PEX/LSD/additive trackers |
| Peer / tracker inspector | F17 (ns B) | Inspector dialog |
| VPN Guard & interface binding | F23 | Restart binding + event-driven pause |
| Antivirus & Security Scanner | F24 | Post-completion scan + MOVE quarantine |
| Torrent Doctor & casebook | F1 | Ranked diagnosis from aria2 error codes |
| Linter | F10 | Config validation |
| Watch folder / seed-existing / export | F18–F21 (ns B) | `.torrent` watch, hash-verify seed, redacted export |
| Site Grabber crawler | F22 | Bounded HTTP crawl + read-only FTP listing |
| Torrent preview | — | Strict bencode metadata reader |
| Final system soak | F28 | Bounded validation harness |

### 10.4 Browser, automation & UI

| Feature | Notes |
|---|---|
| Browser takeover & capture | MV3 + Firefox, cookie/UA/Referer handoff, replay guards |
| File-type capture policy | Allow-list, excluded sites/addresses, force keys |
| Media panel | Quality/size rows, measured sizes, batch "Download all" |
| Clipboard monitoring & drop target | URL extraction, drag-and-drop files/links |
| Tray, sounds (7 events), toasts | Per-event toast preferences |
| Localization (5 locales), themes | Live switch; RTL is a known gap |
| Adaptive responsive toolbar | F17 |
| Real-time speed graph | F26 |
| Torrent tools page | ~26 panels, searchable, single-instance registry |
| Single instance + pipe activation | One app process; CLI activates running instance |
| No telemetry / no licensing | Strict product rule |

> **F-ID caution:** two F-ID namespaces exist (readiness-table F1–F25 and
> spec-complete F1–F21). Always anchor an F-number with a title and task; see
> `FEATURE-ID-LEGEND.md`.

---

## 11. Build, test & verification

- **Build:** `Gannet.sln`, .NET 10 SDK; Release build is the shipping configuration.
- **Unit/integration:** `Gannet.Core.Tests` (xUnit) — Core suite grew from 14 →
  2,975+ tests alongside the task backlog; includes in-process FTP/HTTP servers,
  DASH/HLS fixtures, policy matrices, and crash-kill resume tests.
- **Harness:** `Gannet.Harness` serves loopback content, flaky/range servers, and
  kill-at-70% child-process resume proof.
- **Runtime smokes:** scripted `--smoke-*` seams across the Shell, Host and
  extension, producing assertion reports (URLs, settings round-trips, sounds,
  capture replay, dialog flows) under backup/restore of live app data.
- **Evidence:** results and screenshots under `docs/evidence/` and
  `.featureforge/evidence/`; task status in `docs/engineering/MASTER-INDEX.md`.
- **Installer:** `dist/SetupGannet.exe`, validated with `--smoke-install`.

---

## 12. Known limitations & non-goals

- **Windows-only** for v1 (matches IDM). No h2c; no per-site HTTP-version toggle.
- **FTP:** no FTPS/SFTP; servers without `SIZE` rejected; no recursive crawl
  (read-only listing only).
- **RTL layouts** unaddressed; secondary dialog bodies and some identifiers stay English.
- **Torrent:** no rolling DVR/live DASH; piece-boundary bleed on partial selection;
  `bt-remove-unselected-file` off by default; 200 ms VPN kill-switch not feasible.
- **Update checker:** no public release feed configured yet (empty = no-op, no endpoint hardcoded).
- **No telemetry, no auto-install, no silent update, no in-app auto-download** by design.
- Browser MV3 cannot reproduce MIME-sniffing takeover; Firefox/Opera/Brave
  registration is manual; native OS toasts are issued in-app.

---

## 13. References

Authoritative sources this document consolidates:

- `docs/01-idm-parity-spec.md` — the WHAT (behavioural parity spec).
- `docs/02-architecture-roadmap.md` — milestone-by-milestone implementation history (the HOW).
- `docs/engineering/ARCHITECTURE-DECISIONS.md` — ADR-001…ADR-009.
- `docs/engineering/FEATURE-ID-LEGEND.md` — F-ID namespaces & panel allocations.
- `docs/engineering/MASTER-INDEX.md` — task status and evidence links.
- `docs/engineering/DEFECT-REGISTER.md`, `SECURITY-REGISTER.md`, `REQUIREMENTS-TRACEABILITY.md`.
- `docs/specs/`, `docs/evidence/`, `.featureforge/evidence/` — per-task specs and proofs.
- Source tree: `src/Gannet.Core/**`, `src/Gannet.Shell/**`, `src/Gannet.Host/**`,
  `src/Gannet.Harness/**`, `extension/**`.
