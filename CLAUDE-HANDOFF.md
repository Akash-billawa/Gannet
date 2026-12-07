# Handoff to Claude — Gannet app + DeskPet automation tool

Compiled 2026-11-28 from the repository at C:\REA\ReaDM. This is a complete, self-contained brief built from the three authoritative documents included in full below. Please read all three before answering.

## What I need from you

1. **FIX** — A prioritized, code-level remediation plan for the DeskPet issues in Source 3 (all 64, grouped by root cause), with concrete implementation guidance for the top 10 priorities: types/signatures, structured error taxonomy, IPC/reconnect protocol, media-handling changes, verification signals, guardrails, and packaging. Include the smallest safe patch that stops the fatal `too many media parts in one request: 65 (max 64)` session deaths and the plugin `openCodeServerUrl is not defined` crash.
2. **NEW IMPLEMENTATION** — A concrete design and implementation plan for the remaining Gannet roadmap (Source 2, TASK 0.83–0.90 plus Media Grabber and UI/UX parity items), respecting the existing architecture, feature IDs, 1,939+ test suite, zero-regression rule, and evidence requirements. Also propose a redesigned DeskPet v2 architecture that resolves the systemic issues rather than patching symptoms.
3. **DELIVERABLES** — (a) prioritized fix order with effort/risk; (b) file-level change map; (c) code sketches in C# 14/.NET 10 and TypeScript where useful; (d) xUnit + runtime-smoke test plan; (e) explicit list of decisions you need from me.

Be specific and implementation-ready. Do not restate the documents back to me.

---

## Source 1 of 3 — docs/ARCHITECTURE-AND-FEATURES.md (complete)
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
| Update checker & in-app changelog | Opt-in daily check, manual check, About → changelog |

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

---

## Source 2 of 3 — ROADMAP_REMAINING_TASKS.md (complete)
# Gannet — Master Roadmap & Remaining Implementation Plan

**Target Architecture:** Gannet (High-Performance Internet Download Manager & Hybrid Engine)  
**Current State Milestone:** TASK 0.82 (Smart Scheduler F19) Complete · Effective Caps Resolver (C1) Active · Test Suite: **1,939 tests passing** · Packaging: Release `SetupGannet.exe` v1.0.0.  
**Reviewer & Governance Authority:** Qwen Architecture Reviewer (Spec-Freeze & Verification Protocol)  
**Downstream Executor:** OpenCode / Peer Agent Team  
**Date:** November 22, 2026  

---

## 1. Executive Summary & Current Foundation

Gannet has successfully completed the foundation and hardening phases up through **TASK 0.82**:
1. **Core Download Engine:** Multi-segment HTTP/HTTPS/FTP chunking, dynamic connection splitting, resume support, bandwidth limiter, and thread-pool pacing.
2. **Streaming Media Pipeline:**
   - **DASH (MPD / fMP4):** Pure ISO-BMFF fragmented MP4 remuxing + Media Foundation fallback, automatic token/query string stripping on CDN rate-limiting (503/403 fallback to clean segment URLs), wildcard session cookie support, and connection pacing.
   - **HLS (M3U8 / TS & fMP4):** AES-128 segment decryption, fragmented MP4 and MPEG-TS stream-copy auto-remuxing to standard `.mp4` via bundled `ffmpeg.exe`, and clean URL fallback.
   - **Category Routing:** Strict isolation ensuring all video streams land in `C:\Users\<User>\Downloads\Videos` (resolving the dictionary collision between TypeScript `.ts` and MPEG transport stream `.ts`).
3. **BitTorrent Subsystem (Spec-Complete):** Dual-slot aria2 engine architecture, metadata probing, peer/tracker inspector, magnet link resolver, selective file download, priority piece selection, and durable journal recovery.
4. **Intelligent Queue & Governance Layer:**
   - **F5 Queue:** SQLite-backed queue manager with lane management and score prioritization.
   - **F7 Live Settings & F9 Profiles:** Atomic versioned configuration store, live engine option appliers, and profile switching with crash hysteresis.
   - **C1 Effective Caps Resolver:** Multi-tier contributor model (`HARD`, `MEDIUM`, `SOFT`) resolving minimum constraints with trailing debouncing and restart reconciliation.
   - **F21 Seeding Manager:** Ratio-based and time-based seeding goals with zero-compromise stop conditions.
   - **F19 Smart Scheduler:** Time-windowed cap contributor with DST-safe evaluation (spring forward / fall back idempotency) and power-resume re-evaluation.

---

## 2. Remaining Roadmap — Namespace A (Governance / Readiness Table)

The following capabilities are specified under **Namespace A** in `docs/engineering/FEATURE-ID-LEGEND.md` and are to be executed under Qwen's freeze-and-bind protocol.

```
+-----------------------------------------------------------------------------------+
|                           C1 Effective Caps Resolver                              |
+---------------------+-------------------------------+-----------------------------+
|   HARD Constraints  |      MEDIUM Contributors      |      SOFT Controllers       |
|  (User & Profiles)  |  - F19 Smart Scheduler (Done) |  - F4 Adaptive Peers (Next) |
|                     |  - F18 Rules Engine (Next)    |  - F25 Watchdog (Next)      |
+---------------------+-------------------------------+-----------------------------+
```

### Phase 1: Automation & Environmental Adaptability (Immediate Next Tasks)

#### Task 0.83: F18 Rules Engine (Automation / MEDIUM Cap Contributor)
* **Goal:** Dynamically throttle, pause, or adjust download speed and connection limits based on system and network environmental telemetry.
* **Trigger Conditions:**
  1. **Network Adapter Type:** Ethernet vs. Wi-Fi vs. Cellular / Hotspot.
  2. **Metered Connection State:** Windows `NetworkInformation.GetInternetConnectionProfile().GetConnectionCost()` detection.
  3. **Power State:** AC power vs. Battery mode (`SystemInformation.PowerStatus`).
  4. **Active Application Interference:** Detect foreground high-bandwidth applications (e.g. gaming, Zoom, Discord, streaming) and yield network bandwidth.
* **Integration Seam:**
  - Implements `ICapContributorProvider` with `ContributorPriorityClass.MEDIUM`.
  - Contributes `max-overall-download-limit`, `max-overall-upload-limit`, and `max-concurrent-downloads`.
  - Reuses the 0.81 shared `Debouncer` (5-second trailing settle).
  - Emits `rules.evaluation`, `rules.triggered`, and `rules.cleared` journal events.

#### Task 0.84: F25 System Watchdog (Emergency Brake / SOFT Cap Contributor)
* **Goal:** Prevent system freeze, disk saturation, memory exhaustion, or network degradation during heavy transfers.
* **Telemetry Monitored:**
  1. **Disk Free Space:** Target volume free-space tracking; triggers emergency hold (`HoldReason.DiskPressure`) when free space drops below user-configurable threshold (e.g., 500 MB).
  2. **Memory Working Set:** Gannet and system RAM usage tracking; throttles chunk buffer pool if process memory spikes.
  3. **Gateway Round-Trip Time (RTT):** ICMP/TCP ping to local default gateway and DNS; if local bufferbloat/latency exceeds 150ms, injects gentle rate reduction (`SOFT` contributor).
* **Integration Seam:**
  - Implements `ICapContributorProvider` with `ContributorPriorityClass.SOFT`.
  - Operates emergency pause / resume state machine without corrupting active aria2 or stream jobs.

---

### Phase 2: Swarm Health, Intelligence & Piece Scheduling

#### Task 0.85: F4 Adaptive Peers (Swarm Latency & Choke Controller)
* **Goal:** Measure individual peer latency and throughput; proactively disconnect choked/stalled peers and reallocate slots to high-efficiency seeds.
* **Requirements:**
  - Real-time peer speed and piece delivery tracking via aria2 RPC `aria2.getPeers`.
  - RTT-weighted choking algorithm prioritizing low-latency, high-availability peers.
  - Automatic peer banning for corrupt hash piece transmissions.

#### Task 0.86: F12 Health Score & Swarm Analytics
* **Goal:** Provide a real-time 0–100% Health Score for every torrent in the queue before and during download.
* **Scoring Factors:**
  - Seed-to-peer ratio.
  - Tracker responsiveness and scrape consensus.
  - Piece availability distribution matrix (ensuring no missing pieces in swarm).
  - Swarm age and recent transfer activity.
* **UI Representation:** Health badge in the main download list and inspector.

#### Task 0.87: F6 Bitfield Tiers & Streaming Piece Prioritization
* **Goal:** Dynamic piece prioritization supporting in-progress media playback.
* **Features:**
  - **Sequential Mode:** Download pieces in ascending order for immediate video preview.
  - **Head & Tail Priority:** Prioritize first 2% and last 2% of the file (metadata headers, `moov` atom, index tables) to allow immediate VLC/MPC-HC playback while downloading.
  - **Rarest-First Default:** Standard BitTorrent piece picking for maximum swarm health when preview is not engaged.

---

### Phase 3: Swarm Resiliency & Security Safeguards

#### Task 0.88: F2 Self-Healing Swarm & Public DHT Recovery
* **Goal:** Ensure torrents survive dead trackers and tracker blocking.
* **Requirements:**
  - Mainline DHT bootstrap node rotation and routing table health checks.
  - Peer Exchange (PEX) and Local Peer Discovery (LSD) auto-fallback.
  - Auto-substituting unresponsive announce URLs with live public tracker lists.

#### Task 0.89: F23 VPN Guard & Network Interface Binding
* **Goal:** Prevent IP leakage during downloads by binding strictly to a chosen network interface.
* **Features:**
  - Bind aria2 and HTTP clients to a specific network interface (e.g. `wlan0`, `eth0`, `tun0`, WireGuard / OpenVPN adapter GUID).
  - **Killswitch:** If the bound interface goes down or drops, instantly abort/pause all active network sockets within 200ms.
  - Prevent reconnecting until the secure adapter re-establishes an IP.

#### Task 0.90: F24 Antivirus & Security Scanner
* **Goal:** Automated malware inspection upon file completion.
* **Features:**
  - Pre-completion file hold (`HoldReason.Scan`).
  - Native integration with Windows Defender (`MpCmdRun.exe -Scan -ScanType 3 -File "<path>"`).
  - Custom command-line scanner execution for third-party AVs (Kaspersky, Bitdefender, ESET).
  - Automatic quarantine and UI alerting if a threat is detected.

---

## 3. Remaining Roadmap — Modern IDM Parity & UI/UX Polish

In addition to the BitTorrent and Core governance tasks, the user experience requires standard high-productivity IDM parity features:

### 3.1 Media Grabber & Stream Sniffer Polish
1. **Interactive Stream Variant Picker:**
   - When multiple audio streams (languages/commentary) or subtitle tracks (SRT/VTT) exist in DASH/HLS, provide a pre-download selection dialog allowing the user to pick desired video resolution, language audio tracks, and subtitles to mux together.
2. **Direct Audio Track Extraction:**
   - Quick action to download only the audio stream of any video (converted automatically to `.m4a` or `.mp3`).
3. **Live Stream DVR Recorder:**
   - For live HLS/DASH streams, introduce a "Record" button allowing users to record live broadcasts with a dedicated "Stop & Save" control.
4. **Site Grabber Recursive HTTP/HTTPS Crawler:**
   - Multi-depth crawler to scrape and download entire website directories, photo galleries, or document archives with file extension and size filters.

### 3.2 Main Window & Dialog UI Refinements
1. **Adaptive Responsive Toolbar:**
   - Responsive flex/wrap layout ensuring that on smaller screen widths, action buttons gracefully collapse into standard icon-only or overflow menus (`...`) without clipping text or controls.
2. **Real-Time Speed Graph & Visual Progress Bars:**
   - Render live per-connection segmented progress bars showing exact byte ranges downloaded by each concurrent thread.
   - 60-second historical speed graph in `DownloadProgressDialog`.
3. **Native Windows Toast Notifications:**
   - Integrate `Microsoft.Toolkit.Uwp.Notifications` for rich Windows 10/11 toast notifications upon completion, featuring "Open File", "Open Folder", and "Delete" action buttons.

---

## 4. Production-Readiness Gate: The Final Integrated Soak (AD-82-02 / R-82-04)

Per Owner Process Directive **AD-82-02** recorded in `docs/evidence/TASK-0.82/qwen/final-classification.txt`:
* Individual per-task soak tests are deferred and consolidated into a **Final Integrated System Soak** prior to v1 release.
* **Mandatory Soak Criteria:**
  - $\ge 6$ hours continuous wall-clock execution under real engine workloads.
  - **1s driver active** across all boundary transitions.
  - Zero idle RPC calls across driver ticks.
  - CPU utilization $\le 0.10\%$ at steady-state idle.
  - Journal growth strictly within the 256 KiB/day budget with no runaway leak.
  - Working-set memory stability with zero unbounded memory growth.

---

## 5. Direct Instructions for Qwen & Downstream Agent (OpenCode)

### To Qwen (Architecture & Spec Reviewer):
1. **Next Task Assignment:** Please formulate and issue the frozen specification for **TASK 0.83 — F18 Rules Engine (Foundation Slice)** as the natural peer to the Smart Scheduler in closing the Automation group.
2. **Governance:**
   - Maintain the frozen requirement IDs (`§5 R-83-xx`).
   - Retain the `§0 Contract Binding Table` convention verifying Core/Caps, Debouncer, and SettingsService seams.
   - Defer the soak requirement to the final integration milestone as established in **AD-82-02**.
3. **Downstream Directives:** Provide clear contract boundaries and failure break assertions for the executor agent to implement.

### To OpenCode / Peer Executor Agent:
1. **Adherence to Contract:** Implement features strictly conforming to the anchors laid out in Qwen's specifications. Do not duplicate existing utilities (e.g. reuse the shared `Debouncer`, `RateLimiter`, and `StreamWorkStore`).
2. **Zero Regressions:** Maintain 100% green status across all existing **1,939 tests**. Add dedicated isolated tests for every new `R-xx` requirement.
3. **Honest Evidence Logging:** File verified real-engine and UI evidence under `docs/evidence/` with zero simulated or fabricated read-backs.

---
*Document permanently stored on disk at `c:\REA\Gannet\ROADMAP_REMAINING_TASKS.md`.*

---

## Source 3 of 3 — DESKPET-ISSUES.md (complete; evidence-backed issue list for the DeskPet desktop-automation MCP tool used to drive Gannet GUI tests)
All evidence is gathered. No deskpet calls were made (as you asked) — everything below comes from the session transcripts, read-only DB queries, and read-only file checks. Here's the complete list.

# DeskPet — issues found across the sessions

**Sources reviewed** (all `C:/REA/Gannet`, project `bbd9b558…`): the six sessions in your screenshot — "Gannet sandbox test 9" (`e4a0c70c0…`), "gannet-sandbox-test-9.json session" (`e49cda292…`), "gannet-sandbox-test-9 JSON session" (`e49a418d…` / `e4918234…`), "Readm sandbox test 9 session" (`e48f6b06…`), "gannet-sandbox-test-9-session-2" (`e48ded60…`) — plus the DeskPet monitoring sessions (`e53350d6…`, `e515abed…`), the two "deskpet terminal window check" sessions (`e5d20441…`, `e5684237…`), and the backlog/FF-0017 sessions (`e571ff5a…`, `e51459be…`).

---

## A. Daemon / service lifecycle (reliability)

1. **Daemon dies repeatedly and ties its lifetime to the launching shell** — "the daemon died with its shell"; had to be relaunched **detached** multiple times; "Pipe is broken" on `deskpet_interact`; PID kept changing; companion showed "disconnected" each time.
2. **Packaged `DeskPet.Core.Daemon.exe` is framework-dependent and cannot find the .NET 8 runtime** — apphost fails to launch even with `DOTNET_ROOT` set; only `dotnet exec <dll>` worked.
3. **Daemon executable undiscoverable** — when it died, the agent "can't find `DeskPet.Core.Daemon.exe` anywhere on disk to restart it" (had to dig for the `dotnet` host path).
4. **Daemon fully offline later** (`DaemonOffline`); MCP bridge processes left "still connected but stale" — no liveness supervision.
5. **`deskpet_diag` hangs** — returned `Error: {"status":"Error","message":"The operation has timed out."}`.
6. **"Pipe is broken." on interact** — no auto-reconnect, no preflight health check, no structured `window_gone`/`daemon_dead` error; bare IPC string.
7. **No single-instance lock / no auto-restart** — every failure required manual `taskkill` + relaunch; nothing watches the daemon.

## B. Plugin / companion telemetry

8. **`deskpet-companion.js` crashed on every plugin event** — `ReferenceError: openCodeServerUrl is not defined` (observed 14× in one session); spammed full stack traces on every `tool.execute.before/after`; companion stuck on "Idle"/stale. (Note: the file was modified today 2026-11-07 13:20 — it now declares the variable at L85 inside `createDeskPetPlugin`, so this one *may* already be patched; not runtime-verified.)
9. **Telemetry pipe dead → companion became a lie** — no heartbeat/freshness signal; nothing (human or agent) could tell DeskPet had gone silent; "Idle" displayed while it was actually broken.
10. **Auto-answer path for questions silently unreachable** — `autoReplyRecommendedQuestion` / `recoverRecommendedPendingQuestions` depend on the crashing event pipeline; the "auto-submit Recommended" feature can never fire if the handler throws first; no fallback, no error surfaced.
11. **Plugin auto-launches the daemon on OpenCode start with no consent/visibility** — `ensureDeskPetCompanionRunning()` fires on `setImmediate`, silently swallows all errors (`catch {}`), and starts UI processes the user never asked for this run.
12. **Plugin launches daemon/UI by searching `DESKPET_BRIDGE_EXE`/`DESKPET_DAEMON_EXE`/`DESKPET_UI_EXE` env vars or disk search** — undocumented discovery; fails silently.

## C. MCP bridge / tool catalog

13. **DeskPet MCP server was killed mid-session and OpenCode does not respawn it** — "the deskpet namespace dropped from the catalog"; the rest of the session had **no DeskPet tools at all**; the agent had to fall back to polling OpenCode's DB/file watchers (violating its own "do not poll" instruction).
14. **Stale bridge processes accumulate** — "the earlier MCP bridge processes are still connected"; no dead-process cleanup; bridge↔daemon coupling undocumented.
15. **Catalog instability** — `search({namespace:"deskpet"})` returned items, later returned `byNamespace: []`; "DeskPet tools can't be re-attached to this session."

## D. OpenCode integration (`deskpet_monitor` / `deskpet_diag` / sessions)

16. **CLI-created sessions are invisible to DeskPet** — `opencode_status` returns `integrationHealth: "no_session_found"` even though `databaseAvailable: true` and the session exists in the DB; DeskPet only tracks desktop-app sessions. (The inverse is ALSO broken: `opencode run --session <desktop-session>` → "Session not found" while DeskPet sees it fine.) **No working control/monitor channel spans both session types.**
17. **Self-contradicting payload** — the *identical* session record appears twice in one response with different truths: `activeSession: "Usage Limit", HasError: true` vs `recentSessions: "Idle", HasError: false` (same `TimeUpdated`, same token counts). Another: `activeSession: "Thinking... 35%"` vs `recentSessions: "Idle, ProgressPercent: 0"`. Consumers can't know which is true.
18. **`opencode_wait` success semantics are inverted/ambiguous** — returned `satisfied: true, reason: "error"` for a hard target failure (a caller reading only `satisfied` treats failure as success); later `satisfied:false, reason:"timeout"`; `integrationHealth:"connected"` even while the target sat in a hard error state. **`nextAction` text flip-flops between calls** (`resume_wait_with_state_token` ↔ `inspect_error_then_continue_monitoring_until_user_stops`).
19. **`no_session_found` has no remediation path** — no reason given (client mismatch), no attach instructions; meanwhile the same response lists other sessions as usable — bait that invites interacting with the wrong session.
20. **`opencode_wait` has a ~20s soft timeout** — hours of re-arm loops (18+ minutes at usage-limit, no change); `CompletionEvidenceConfirmed` never flips; no state-change diffing.
21. **Monitoring is token-huge** — one watch session burned **385k input tokens** just re-reading full status JSON; no `known_state`/delta/digest mode supplied by the tool (agents hand-roll normalization each call).
22. **`idle_cpu` condition → `TimeoutContinuationRequired` after 22s**; `visual_change` never fires for text-chat updates; conditions are tool-limited for real use.

## E. UIA inspect (`deskpet_inspect`)

23. **Virtualized controls are silently under-reported** — a multi-tab Windows Terminal reported as **1 TabItem** (virtualized `ListView`, 252px strip); needs a `realize_virtualized`/`ScrollItemPattern (scroll_into_view)` path; at minimum it must *warn* it's partial.
24. **Electron/Chromium/TUI apps expose nothing to UIA** — the OpenCode desktop content, the Gannet guest apps in Sandbox, Windows Terminal's TermControl: all invisible except through screenshots; DeskPet gives no clear signal of this dead-end.
25. **Stale HWNDs fail blind** — when the desktop is reorganized, the hwnd from earlier is gone; interact/inspect fail without re-enumerating windows or suggesting `list_windows`.
26. **Element IDs are not stable across inspects** — `el_240`, `el_293`, `el_275` get reassigned between calls; targeting by ID from a previous snapshot is unsafe; agents must re-match by name/bounds every time.
27. **Full-tree dumps are enormous** — `max_elements: 200/400` produces megabyte-scale JSON with className noise; no compact/diff mode.

## F. Interact / clicks / verification (`deskpet_interact`)

28. **~55% "Verified" rate** across the six sandbox sessions (158 Verified vs 189 Unverified).
29. **"Verified" fires on meaningless deltas** — MSE 0.0014 "Verified", MSE 1.0 "Verified"; `preStateHash`/`postStateHash`/`redactedCropBase64`/`suggestion` are **always null** — the verification pipeline is half-wired; MSE is raw pixel diff (caret blink = "change").
30. **"Unverified" false negatives** — actions that *worked* reported failure (e.g., "Tip of the Day" Close "unverified" but closed; a radio selected despite "unverified").
31. **No foreground/target check before acting** — keystrokes landed in the wrong app (ChatGPT captured Ctrl+A on its page text; composer text went into the wrong window) — "I can't blind-type on this machine" was the agent's own conclusion.
32. **Two inconsistent coordinate spaces in one tool** — "Region coords are true guest pixels, clicks are screen coordinates"; sessions lost many clicks to this confusion; no DPI/guest-aware transform, no calibration helper.
33. **Synthetic clicks fall through the WPF ComboBox popup** — the level dropdown in the Grabber wizard is "input-dead" to synthetic clicks; clicks landed on the *wizard beneath* and **accidentally toggled two checkboxes** ("Explore all sites within the main domain", "Don't explore parent directories") — DeskPet has no modal-input routing or post-click sanity assertion.
34. **Pixel-guessing UX** — agents resorted to ASCII-art density maps and hand-drawn ruler overlays to find a "1" glyph at guest (952,445); DeskPet offers no OCR/glyph/text-to-coordinates targeting ("click the text '1'").
35. **`press_keys` is flaky and undocumented** — `{ESC}` reported "Unverified" three times then worked ("Escape reached the guest — keys work"); `^a` was **typed literally** ("deskpet only recognizes specific tokens", undocumented); `{BACKSPACE}` recognized; `{ENTER}` → *"Target control '' is currently disabled"*.
36. **Right-click doesn't work** — `click` with `value: "right"` produced repeated "Unverified" failures in the Sandbox; no working right-click path.
37. **Strategy tiers are incoherent** — raw-coordinate mouse clicks execute as **`Tier5_KeyboardNav`**; `press_keys` runs as **`Tier7_SemanticPhysicalMouse`**; ~240 of ~270 calls used Tier5; naming lets no one audit which code path ran.
38. **`set_text` with empty selector** → error *"Target control '' is currently disabled"* `failureCategory: 4` — misleading message (it's a missing selector, not a disabled control).
39. **Batch actions silently drop items** — `actions: [click, click]` returned `batchCount: 1` with only one result; no warning, no per-item status.
40. **`set_text` goes through the clipboard (`Tier6_ClipboardPaste`)** — **clobbers the user's real clipboard** every call; never restores it.
41. **WPF topmost popups unreachable** — the FF-0014 clipboard popup survived 4+ Escape attempts via automation (including after focusing the host); undocumented limitation.
42. **~650–1100 ms per action** (avg ≈ 900 ms) and every click is a separate MCP round-trip — the 13-test manual pass needed **6 sessions**; reliability failures cascaded into continuation sessions that re-poisoned context.
43. **`failureCategory` is useless** — `0` on almost all failures, `4` for the empty-selector case; `status: 6` ambiguous; no actionable taxonomy.

## G. Visual grounding / screenshots / media (the big one)

44. **`include_visual_grounding` returns gigantic inline base64** — **474,720 chars (~475 KB) in one tool result** instead of writing `%TEMP%\deskpet\shot-*.png`, returning `{path, w, h, bytes}` (optionally downscaled WebP/JPEG) and inlining only a small thumbnail.
45. **Directly caused the fatal `airlock_error: too many media parts in one request: 65 (max 64)`** — **all six sandbox sessions died with it**. Each turn re-sends every image; the failed exports attached to each continuation carried base64 screenshots, re-counting each turn (the exported session burned **2.06M input tokens / 59M cache reads**).
46. **MSE verification is region-blind** — any pixel change (cursor blink, caret) "verifies"; popup "MSE 0.0042/0.0408" ambiguity forced full screenshots for every decision.

## H. Safety / guardrails

47. **Automation runs against the user's live profile with no backup gate** — a timed-out UI smoke left the real machine with `UseSystemProxy=True` and a **Debug-path autostart Run entry** (later cleaned up); a localization smoke considered temporarily mutating real settings (mitigated by agent, not by DeskPet); smoke harnesses had to hand-roll `settings.json` backups.
48. **No low-confidence-target abort** — uncertain clicks landed as toggles/selections with real side effects; no dry-run/confirm for `failureCategory > 0` success-ambiguous actions.
49. **No foreground-change guard** — input proceeded after focus changed to ChatGPT; no "abort if foreground window changed between inspect and act".
50. **`redactedCropBase64` exists but is always null** — privacy redaction pipeline unused; Telemetry includes raw windows/screen over the MCP pipe.

## I. API ergonomics / convenience

51. **Parameter-shape traps** — agents repeatedly used the wrong shape (the session had to "check how the previous session called deskpet_interact"); signatures aren't obvious; `coords:` vs `el_n` vs region vs screen undocumented.
52. **No "click text X" / glyph targeting** — everything is coordinates or flaky UIA names.
53. **No `wait_until_stable` / element-settled primitive** — every step = screenshot → analyze → act → re-screenshot.
54. **No diff/compact monitor mode** — see #21.
55. **Progress reporting is fake** — `ProgressPercent: 35` static; `latestActivity` stale; "Status: Thinking…" shown for Idle sessions.
56. **Companion exposes no actionable state** to other tools; nothing subscribes to real progress.

## J. Packaging / install

57. **Framework-dependent apphost broken** (see #2) — end-user install cannot start the daemon; only `dotnet exec` or manual DLL path worked.
58. **`ensureDeskPetCompanionRunning` launch order** — bridge → daemon → UI, all found by ad-hoc disk/env search; no installer, no service registration, no auto-start docs.
59. **OpenCode updates break everything** — CLI went v1.18.34 → v2.2.5 underneath the monitoring setup; flags (`--variant`, `--dir`) vanished; DeskPet/OpenCode coupling undocumented.
60. **Plugin crash invisible to the user** — OpenCode surfaces nothing; the spam lives only in stderr logs nobody watches.

## K. Session/process failures DeskPet *could* have prevented (but didn't)

61. **Continuation-by-export pattern** — the task restarted across **6 sessions**, each attaching the previous session's JSON export (with embedded base64); DeskPet's media discipline (#44) is the root fix.
62. **No compaction help** — image-heavy context blew past limits instead of being auto-offloaded (save-to-disk + thumbnail).
63. **UTF-8 blindness** — agent watchers crashed on a single `→` (cp1252 stdout); DeskPet/bridge should guarantee UTF-8 emission.
64. **Concurrent-session sabotage** — one session killed another's `Gannet.Shell` mid-build (file-lock build failure); DeskPet touches windows without any session-ownership/permit model.

## L. Not DeskPet's bugs (please don't attribute)

- Provider caps: `airlock_error` 64 media-part limit itself; DNS `ENOTFOUND opencode.ai` / `integrate.api.nvidia.com`; NVIDIA endpoint header timeouts; free-model usage limits (429) killing sessions mid-commit (FF-0017).
- OpenCode CLI breaking change v1→v2; FeatureForge stale-evidence churn; Gannet app bugs (quota day-roll, clipboard popup deletion bug) — their own defects.
- opencode.db is **3.85 GB** — an OpenCode-level scaling issue that DeskPet's giant payloads (#21, #27) contribute to, but didn't cause.

---

## The numbers

| Metric | Value |
|---|---|
| DeskPet interact actions logged (12 sessions) | ~300; **189 "Unverified" vs 158 "Verified"** |
| Sessions dying with `too many media parts: 65 (max 64)` | **6 of 6** sandbox sessions (+ 2 monitor sessions) |
| `Tier5_KeyboardNav` misuse on raw mouse-coord clicks | ~240 calls |
| Avg action latency | ~900 ms/action (650–1100 ms) |
| `no_session_found` occurrences (deskpet_monitor) | 22 (one session) |
| `Pipe is broken` occurrences | 10–17 per session |
| `openCodeServerUrl is not defined` | 14 (one session) |

## Priority fix order (to make it fast, convenient, efficient, reliable)

1. **Media discipline** — `save_to` temp-file results + downscaled thumbnails; never inline base64 by default. (Fixes the #1 killer.)
2. **Plugin ReferenceError + top-level try/catch** on every event handler; surface fatal errors to the user once, then stay silent.
3. **Structured errors + auto-reconnect** — replace "Pipe is broken"/bare strings with `{reason: daemon_dead|window_gone|target_disabled|selector_required}`; one auto-retry with re-enum.
4. **Truthful health** — `integrationHealth` reflects *target* state (`connected|target_error|no_session_found`); make `activeSession` and `recentSessions` agree; `satisfied:true` must never mean `reason:"error"`.
5. **UIA virtualization realization** (`ScrollItemPattern.scroll_into_view`) + "partial UI (virtualized)" warning.
6. **Coordinate discipline** — one DPI-aware guest→screen transform; preflight foreground check (abort if mismatch); restore clipboard after `set_text`.
7. **Real verification** — region-scoped compare against pre-crop, non-null hashes, semantic signals (control patterns/state), report `confidence` instead of binary.
8. **Guardrails** — mandatory backup+restore verify before mutating actions on user profile; dry-run mode; abort-on-focus-change.
9. **Packaging** — self-contained daemon, single-instance lock, auto-restart supervisor, install docs; companion opt-in per session.
10. **Token-efficient monitoring** — `known_state` delta mode (only emit what changed) + small digest schema.

One honest caveat: items like the plugin scope bug (#8) may already be fixed — the plugin file was modified 2026-11-07 13:20 and now declares the variable in scope. Everything else above is directly evidenced in the logs. When you're ready to test, the fastest validation targets are #1 (media), #6 (coordinates), and #29 (verification) — they account for the majority of failures. Want me to save this as `DESKPET-ISSUES.md` in the repo so it travels with the fix work?
