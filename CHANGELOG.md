# Gannet changelog

All notable changes to Gannet are documented here. The format is
[Keep a Changelog](https://keepachangelog.com/) and this project follows
semantic versioning.

This changelog is bundled with the installer and shown in-app from
**About Gannet → View changelog**. The section for the running version also
opens by itself the first time a new version starts.

## [1.2.1] - 2027-01-01

Maintenance release fixing the in-app update on Windows. Desktop app, Android app and browser connector are aligned at 1.2.1.

### Changed

- **Versions aligned at 1.2.1.** App, installer and crash reporter assemblies, the Android app and the browser connector now all read 1.2.1.

### Fixed

- **In-app update no longer fails with ERR_INTERRUPTED_UPGRADE.** Apps opened from Gannet (PowerPoint, PDF or media viewers) inherited a working directory inside the install folder, which made Windows refuse to rename it during an update. Newly launched apps now start in a neutral folder, the installer retries the folder swap and replaces files in place when the folder is still busy, and only Gannet's own processes inside the install folder are stopped (aria2c shuts down cleanly so torrent state is saved).
- **Retry now keeps the update going.** Clicking Retry on the installer error page re-runs the same update instead of dropping back to the ready page, and the message tells you to close apps you opened from Gannet (PowerPoint, PDF or media viewers), then click Retry.

## [1.2.0] - 2027-01-01

Combined Windows desktop and Android release aligned at version 1.2.0.

### Added

- **Extension media player and stream support.** The Gannet Connector detects playable media on the page (video/audio elements, source children, Open Graph/Twitter stream metadata and direct media links) plus HLS/DASH manifests observed by the worker, renders a draggable media panel with a dropdown menu, and hands confirmed choices to Gannet as direct files or stream items; ported from the 1.0.9 line together with the batch1 media additions.
- **Capture status and site rules (FF-0025).** The connector can read Gannet capture status without launching the app and applies per-site rules (excluded sites and browser-kept session sites). The redesigned popup has a fixed header, site control, browser-kept list, settings panel and connection/port status.
- **Android app in the combined release.** The Android APK is built and published next to the desktop installer on the same GitHub release page; version 1.2.0 (versionCode from CI) with the redesigned UI, in-app update lane, pause/resume, background downloads, share/open-with and batch URL add.
- **Desktop polish in this release.** Redesigned installer connect and setup pages, scheduler dialog and schedule page redesigns (disk-space warning, undo), progress window redesign, and queue scheduling windows.

### Changed

- **Versions aligned at 1.2.0.** App, installer and crash reporter assemblies, the Android app and the browser connector now all read 1.2.0.
- **New Android package id.** The Android app is `com.gannet.downloader`; it installs as a separate app from older `com.rea.readm` builds, so uninstall the old one after switching.

### Fixed

- **Automatic update check now shows the update.** When the weekly opt-in check runs at startup and finds a signed release, Gannet opens the Updates window with that verified release instead of only writing a status-bar note.

## [1.1.0] - 2026-12-18

Combined Windows desktop and Android release aligned at version 1.1.0.

### Added

- **Android app in the combined release.** The Android APK is built and published next to the desktop installer on the same GitHub release page; version 1.1.0 (versionCode from CI) with the redesigned UI, in-app update lane, pause/resume, background downloads, share/open-with and batch URL add.

### Changed

- **Versions aligned at 1.1.0.** App, installer and crash reporter assemblies, the installer version label and the Android app now all read 1.1.0; the Android update checker also ignores prerelease tags such as v1.1.0-rc1.
- **New Android package id.** The Android app is now `com.gannet.downloader`; it installs as a separate app from older `com.rea.readm` builds, so uninstall the old one after switching.

### Fixed

- **Automatic update check now shows the update.** When the weekly opt-in check runs at startup and finds a signed release, Gannet opens the Updates window with that verified release instead of only writing a status-bar note.

## [1.0.8] - 2026-12-12

### Added

- **New download dialog.** The footer is now just Cancel and Download, with Add to queue, Schedule..., and (for failed links) Add to queue anyway in the menu; unreachable links show a plain "Can’t reach ..." message with Details and Retry as the primary button, and link checking shows a spinner. The empty dialog focuses the URL box with a Paste button and no placeholder tile, and the window caps to the screen work area with a scrolling middle.
- **Download Properties dialog.** Rebuilt on the shared dialog frame with carded surfaces matching the main page cards (pinned header, detail rows, and technical details).
- **Torrent details window.** Torrents now open in a dedicated details window.
- **Scheduling redesign.** Queue Scheduler dialog and Schedule week page redesigned around one run-window model (days, presets, live next-run preview, grouped Files tab, drag-to-create). Downloaded updates are recognised after reopening the Updates page instead of showing as available again.

### Fixed

- **Stalled downloads no longer hang forever.** After 30 seconds with no data the attempt fails with a clear stall error and retries per policy. The same timeout now also covers DASH, HLS, subtitle, MEGA, FTP, hybrid, and preview downloads, and two resolver reads that ignored their timeout token were corrected.
- **No duplicate rows from a single click.** Repeat captures of the same file within 2 minutes are ignored.
- **Sign-in and duplicate notices.** Sign-in for protected links happens in the notice itself (username/password fields, Sign in primary button, Enter submits) without expanding More options; duplicate downloads and existing files now show a single notice (Resume existing / Download as new copy, Open file / Download again, or Rename / Replace existing); the save path no longer clips at the end.

## [1.0.7] - 2026-12-12

### Added

- **Start in tray.** Gannet can now start hidden in the system tray (Windows startup entry launches with --background); the stored startup preference is reconciled from the actual Windows Run entry on every launch.
- **Safer cancelling.** Cancelling a small download is immediate with Undo; larger downloads and torrents ask inline in the progress window (Keep downloading by default, Pause, Cancel download, optional Delete partial file; torrents offer Remove and keep files / Remove and delete files). New setting: Confirm before cancelling (on by default).
- **Do Not Disturb.** While a fullscreen app/game, presentation mode, screen sharing, or Windows Do Not Disturb is active, background notifications are queued instead of shown and released as one summary, with a tray badge while waiting. New setting: Don't show popups during fullscreen apps and Do Not Disturb (on by default).

### Changed

- **Grouped notifications.** Completions and errors within 5 seconds of each other are shown as one grouped notice; a torrent notifies once when downloading finishes and not when seeding stops.

## [1.0.6] - 2026-12-08

### Changed

- **.NET 10 migration.** All projects now target .NET 10 and the installer bundles a private .NET 10.0.15 Desktop runtime instead of .NET 8; the fallback runtime provisioner verifies the staged runtime against a per-file SHA-256 manifest. No user-facing behaviour changes.
- **WinGet SilentWithProgress.** SetupGannet.exe now supports --silent-with-progress for unattended installation with a small non-interactive progress window that closes automatically. Existing --silent behaviour is unchanged.

### Fixed

- Browser downloads generated from data: URLs are now captured. This fixes
  icon downloads such as the SVG files on simpleicons.org, which the connector
  previously ignored. Default file types now include SVG, common image and
  font formats, and CSV/CAB/XAPK/APK-mirror/JAR/BIN/IMG names; existing
  settings adopt the new types once without restoring types you removed.

## [1.0.5] - 2026-12-07

### Added

- **What's new after an update.** The bundled changelog now opens by itself the
  first time Gannet runs a new version, showing only that version's notes. The
  full history stays available from **About Gannet → View changelog**.
- **Support card.** About offers Buy Me a Coffee and GitHub Sponsors links, and
  the Android app has the same card.
- **Release notes in Updates.** The signed update manifest now carries the
  version's changelog, so the Updates page describes what changed before you
  install it.

### Fixed

- Resuming a paused queue no longer leaves it stopped when the resume races a
  worker finishing its last download; the worker restarts instead of being
  lost.
- Installer failures now show a plain reason, an error code, and a details log
  instead of a generic message.
- Crash reports record the last download and settings actions as breadcrumbs,
  so an unexpected-exit report explains what led to it.

### Changed

- The Updates dialog uses a 640 px auto-height layout with a footer close
  button and an explicit empty activity-log state; opening Updates from the
  tray brings the right window forward.
- Download-list scrolling is pixel-smooth, and row-action icons and the column
  width line up with the rest of the shell.
- README screenshots now show a labelled sample library, never a real one.

### Build

- CI and CodeQL now target master; the duplicate legacy build workflow was
  removed.

## [Unreleased]

- Added: Support card in About; GitHub Sponsor button.
- Added: signed Updates page (ellipsis menu, About, Settings) backed by one policy in `update_state.json`: check against the Ed25519-signed GitHub `stable.json` manifest, transparent download with progress/pause/resume/cancel, separate size/SHA-256/manifest/publisher verification results, activity log, and install-and-restart via the transactional installer. Legacy `UpdateChecker` feed setting removed (migrated at startup).
- Added: F25 reactive SOFT emergency-brake contributor `watchdog.f25` (C1), driven by the real background
  engine poll completion. Connection pressure lowers only `-j`; speed caps are never throttled.
- Added: PANEL-WATCHDOG (status badge with coverage scope, level/binding, signal table, over-subscription
  advisory, C1 click-through, honest-limits text).
- Added: `watchdog.signal_restored` journal event (pending AD-84-02 ratification) so protection regained is
  auditable, not only protection lost.
- Fixed: C1 concurrent-cap binding attribution was empty since 0.81 (FIX-84-01); shipped watchdog consumed
  nominal instead of observed connections (FIX-84-02); production driver moved off the UI timer (E-84-07).
- Verification: 64/64 pins; Core 2075/2075; Installer 4/4; Release 0/0; 26/26 DPs including DP-09 shipped-app
  proof; S1/S1b/S2/S3 stress. Soak deferred per AD-82-02 (RES-84-01). Owner acceptance pending.

### Added

- **Installer progress experience.** Setup now runs install and uninstall off
  the UI thread and shows a determinate progress bar with the current activity
  and file, a step checklist, percent, and elapsed time. Ready, success, and
  error states are explicit, the window cannot be closed mid-install, and the
  browser connector no longer opens automatically.
- The installer UI now writes the same validated native-messaging manifest as
  the command-line installer, including the published Edge origin.
- Added the published Microsoft Edge connector origin (CRX id
  `lipeffkghnaemgfdccaemgnkngoimglj`) to the built-in Chromium allow-list; Edge
  Add-ons listing `0RDCKF9Q5Q5K`.
- Installer and Browser Integration now register Edge and verify the key;
  Register / Repair returns structured diagnostics and never removes a key owned
  by another app; uninstall removes only Gannet-owned registration.
- No `extension-ids.json` is required for the published Edge connector.
- **Multi-file drag-out.** Dragging any row of an Extended selection now copies
  the whole selection as one Explorer-compatible drop, in selection order.
- **Explorer-style marquee selection.** Drag a rectangle on empty list space
  (or Alt+drag a row when the list is full) to select every crossed row, with
  Ctrl/Shift additive selection, Esc restore, and edge auto-scroll. The status
  line reports the selected count and is a polite automation live region.
- **No silent partial drops.** Drag-out names how many files were skipped when
  a selection contains incomplete or missing rows, and declines with a reason
  when none qualify.
- **Normal / Torrent view modes.** A two-segment workspace switch in the command
  bar, beside the toolbar customiser (`Normal | Torrent`, mirrored under the
  header menu's **Interface mode**), organises the main window so each workflow
  only sees its own options. Its light thumb slides between segments with a soft
  stretch and glow, and the rail footer keeps a compact fallback when the rail is
  collapsed. Normal hides the torrent-only surfaces: Seeding, Effective caps, the
  Smart Scheduler panel and menu, Seed existing torrent, Smart Magnet Resolver,
  Torrent Doctor, Rules, Resource Protection, Swarm Balance, Health Score, Piece
  Priority, Swarm Recovery, VPN Guard, Per-Torrent Overrides and the alternate
  speed toggle. Torrent hides the normal-only surfaces: Site Grabber, batch add,
  Stream Variant Picker and Audio Extraction. Shared commands (Resume/Stop/Clear,
  import/export, queues, search, filters, settings, Observer, Linter, Scanner)
  stay in both. The choice is persisted and validated through a pure
  `UiModePolicy`; `Normal` is the default (a missing or legacy `all` value also
  resolves to Normal), and transfer rows are never filtered. Chrome-only: no
  engine, queue or caps behaviour changes.
- **Torrent tools page.** The torrent panels that used to hide in the overflow
  menu's **Advanced Panels** submenu now have an organised page, opened from the
  new grid button in the top bar or from **Torrent tools…** in the overflow menu.
  Cards are grouped into Diagnose, Seeding & peers, Automation, Find & fix and
  Configuration. Left-click a card to open that specific panel; right-click a
  card (or the page) for the same grouped list. A search box filters cards by
  name, description, group or shortcut (Esc clears),
  and an empty result says so instead of showing a blank page. The page is
  Torrent-mode chrome: switching to Normal closes it and hides its button and
  menu entry, so a Normal session never strands a torrent page on screen.
  **Back to downloads** or the rail returns to the list. Opening the page fades
  and lifts the group headings and cards in reading order; leaving dissolves the
  page back to the list. Both transitions honour Windows' animation setting.
  The existing Advanced Panels menu entries remain.
- **Flow guards.** Download-list shortcuts (Delete, Space, Enter, Ctrl+A,
  Ctrl+Shift+Del) no longer act on the hidden list while the Torrent tools page
  or the week schedule covers it, and Ctrl+F now focuses the search box the user
  can actually see. Esc leaves the week view. Torrent-only F-keys (F6/F7/F12/F16)
  in Normal mode explain that they need Torrent mode instead of opening a panel
  whose menu entry is hidden. The empty state, tools page and week view accept
  drag-and-drop (previously the empty state swallowed it). The minimum window
  width is 1060 so the header and the minimize/maximize/close buttons stay
  reachable, and the download search box has a localized placeholder.
- **Complete tools catalog.** The Torrent tools page now lists all 26 panels
  (new *Utilities* group: variant picker, audio extraction, DVR, Site Grabber,
  responsive toolbar, speed graph, toast preferences, soak). Because every
  Advanced Panels entry is now a card, the submenu is collapsed in Torrent mode
  and stays as the Normal-mode fallback. Shortcut chips no longer advertise
  F13–F16, which most keyboards cannot send.
- **One window per tool.** Tool cards and their menu entries now share a
  single-instance registry: opening a panel that is already up focuses it and
  says "already open" instead of stacking an identical window. Per-torrent
  panels (overrides, scanner, piece, swarm, variant picker) are keyed by torrent
  as well, so a different torrent still gets its own window. The registry
  releases the key when the window closes.
- **Tools page follows its own filter.** The right-click list is rebuilt from the
  active search, so it no longer offers tools the page is hiding, and a count
  badge next to the title shows `visible / total` while a filter is active.
- **Mode is always reachable.** Leaving Torrent mode while the tools page is open
  now shows a toast explaining that the page closed. With the categories rail
  hidden, a footer chip shows the current mode and switches it.
- **Panel failures are visible.** "Unavailable" errors from panel openers now
  raise the in-window toast in addition to the status line.
- **Naming and alignment.** The week view is called "Queue schedule" in every
  locale (instead of Scheduler/Schedule drift), the rail column shares the
  header's 248px edge, and non-existent keys are gone from labels (F13–F16
  gestures, "Site Grabber (F22)").
- **Dead shortcut labels removed.** Smart Scheduler, Rules, Resource Protection,
  Swarm Balance and Health Score advertised F19/F18/F25/F4/F12 in the Advanced
  Panels menu, but those numbers are feature IDs (F25 is not even a key, and F12
  already opens Torrent Doctor). The false gestures are gone and the tools page
  only shows shortcuts the window actually handles.
- **FTP through a proxy.** Plain `ftp://` downloads and Site Grabber FTP directory listings
  now tunnel their control and passive data connections through HTTP CONNECT or
  SOCKS4/SOCKS4a/SOCKS5 proxies, including proxy authentication. The FTP profile selected in
  Options > Proxy/Socks (or the Windows system proxy) is honored; an unusable named profile fails explicitly instead of bypassing the proxy.
  Active (PORT) fallback is disabled while an FTP proxy is in use, because it cannot traverse
  the tunnel.
- **Smart Scheduler (F19, foundation slice).** Ordered time-window caps in local wall-clock time are
  composed by C1 as a single MEDIUM contributor (`scheduler.f19`): deterministic per-option precedence
  with fall-through, midnight-crossing / all-day windows, DST-correct and clock-jump-correct evaluation
  with an exact-boundary timer plus a 60 s safety tick, and no catch-up applies. Caps apply to the
  torrent engine only, at full value. A new PANEL-SCHED surface shows ordered windows with active/binding/
  conflict/DST badges, the per-option why-line, next-boundary countdown, and a click-through to the C1
  Effective caps popover. Inert by default (empty store); no torrent actions, no RPC of its own.
- **Effective caps resolver (C1).** Global download/upload/concurrent limits are now composed from
  HARD (your explicit caps), MEDIUM (profiles and future scheduler/rules) and SOFT (future latency
  and watchdog) contributors using min-of-constraints with `0` semantics: a HARD `0` means no
  ceiling, a MEDIUM/SOFT `0` means no contribution. A read-only popover shows the effective values,
  ranked contributors and the binding one, plus per-torrent context (Set/Locked overrides are never
  touched). Changes are debounced (5 s for adaptive contributors, immediate for your explicit
  caps), applied through the existing gated settings path with read-back, and persisted for crash
  reconciliation.
- **Intelligent seeding (F21).** Per-torrent seed goals (ratio / time / ratio-or-time / unlimited)
  are stored and survive restart; every add writes `seed-ratio` and `seed-time` explicitly so no
  torrent stops on an implicit default. A local-ratio ledger uses aria2's `uploadLength /
  completedLength` formula and is explicitly labelled local (tracker-reported ratio is a future
  feature). Goal evaluation transitions seeding torrents on ratio/time, sets `force-save` before
  stopping so the `.aria2` control file survives, and pause/resume routes through the shared Gate
  with queue-position restoration. New F16 seeding panel; private-tracker preset prompts,
  unlimited-seeding warnings and `bt-seed-unverified` warnings are surfaced.
- **Configuration profiles (F9).** Named sets of engine options can be switched as one gated
  transaction from the new **F15 Profiles** panel. The switch reuses the existing live-settings
  apply paths and override precedence (per-torrent Set/Locked always win), previews the counts
  before applying, and carries an active-profile indicator. Switching is protected by persisted
  hysteresis (minimum dwell and inter-switch delta with a countdown) and crash recovery: a switch
  interrupted by a crash is converged on next start. Profiles can be imported (with a Linter gate)
  and exported with redaction; three read-only built-ins are seeded and owner edits are preserved
  across built-in updates.
- **Site Grabber: read-only FTP directory listing.** An `ftp://` address is now
  accepted as the Grabber start page. The crawler requests one directory listing
  (MLSD first, LIST only when the server refuses MLSD), lists the entries with
  type, size and modification time, applies the existing file and URL masks, and
  lets you download only the files you check, through the unchanged FTP download
  path. Directories are never followed automatically, so this is a listing rather
  than a recursive crawl, and the wizard says so. An unreadable listing is
  reported as an issue instead of appearing as an empty result.
- **Last-Modified and ETag change detection** for repeated Grabber runs gained
  explicit unit coverage for each validator, including servers that drop them.
- **Special keys**: **Options > General > Keys** opens a focused editor for
  the two browser link-click modifiers. **Force download** defaults to Ctrl,
  **let the browser download** defaults to Alt, and each can be moved among
  Ctrl, Shift, Alt and None. The dialog prevents an equal non-None pair,
  persists the choice in `settings.json`, and the Chromium and Firefox
  connectors honor it (prevent wins when both match); the temporary Firefox
  package ships the same `special-keys.js` as the Chromium connector.
- **Temporary folder**: the read-only temporary-folder row is now editable
  with **Browse** and **Default**. A blank value means `%LOCALAPPDATA%\Gannet`;
  a valid absolute path is created and used for new crash journals and
  stable HLS/DASH work directories. An invalid or unwritable folder falls
  back to the default instead of failing a download. Existing rows keep
  their recorded journal paths.

### Fixed

- Custom `extension-ids.json` entries now merge with built-in origins instead of
  replacing them; invalid entries, wildcards, and Store ids are ignored or
  rejected; manifests are written atomically.
- The native host validates the calling extension origin and rejects unknown or
  malformed origins without reading frames.
- **Rules now sees the real lane and hold.** The live poll publishes the row's
  queue as `LaneId` and a known `None` hold while the engine reports the job as
  active, instead of leaving both facts permanently Unknown.
- **Watchdog reports disk reserve.** The snapshot now samples free space for the
  profile volume and the panel shows it; dropping below the configured reserve
  journals `watchdog.disk_pressure` and raises an advisory. It is explicitly not
  a brake or hold yet.
- **VPN Guard discloses its latency at the point of use.** The panel now has an
  always-visible `No 200 ms killswitch` badge, and the tool-card description no
  longer implies instant protection.
- **Second drag-out could stick.** The OLE drag now starts after mouse capture
  is released and is queued on the dispatcher, so a completed drag cannot leave
  the list's press gesture armed. Drop intake was already deferred off the OLE
  callback; it now has interactive coverage too.
- **In-progress files could be dragged out as truncated copies.** Only
  Completed/Seeding rows are offered; Running and Paused rows are skipped.
- **Concurrent progress events could roll a row backward.** Segment workers
  raise progress in parallel; a stale cumulative event is now ignored, so a
  paused row's byte count matches the flushed journal.
- **Sequential piece-priority is now an honest head-heavy approximation.** The
  Piece Priority panel's Sequential choice previously reverted silently to a 2%
  HeadTail. It now applies a clearly labelled approximation (head raised into
  10–20%, tail capped at 2%) and shows the disclosure inline. Strict sequential
  remains unavailable in aria2 1.37.0 and is never claimed. The piece-priority
  and Health badges also refresh in the live download list instead of keeping
  their initial empty text. The restart now clears aria2's stopped download
  result before re-adding the torrent, so applying a mode no longer fails with
  errorCode 12 (“InfoHash … is already registered”).
- **Quota day-roll no longer releases manual pauses.** When the daily (or
  hourly) transfer quota window rolls over, the scheduler resumes only the rows
  the quota itself stopped. Rows you paused by hand, and rows waiting for a
  browser confirmation click, stay paused. A manual pause is also remembered
  across a restart, so it can no longer be silently released on the next roll.
- **Startup restore keeps row states exactly.** Completed, cancelled and failed
  rows restore to their own states (a restored failed row keeps its error
  message), and no completion or failure sound is replayed for restored rows.

### Verification

- Release build 0 warnings/0 errors; Core 3622 passed/5 skipped; Shell 466
  passed; Installer 39 passed. A real Edge Add-ons store install/download was
  not exercised in this environment.
- Release build with warnings as errors.
- Shell suite 466/466. Core queue and Watchdog suites green; new tests cover
  Rules lane/hold mapping, Watchdog disk advisory, Main Queue pause/resume/
  restart persistence, and the queue-lane selector fallback. The full Core run
  reported 3623 passed with one pre-existing DVR timing flake that passed in
  isolation.
- Shell suite 457/457, Release build with warnings as errors.
- `tools/verify-drag-drop-ui.ps1`: 18/18 live checks (marquee, two drag-outs
  with hash/source checks, Ctrl/Esc, two drop-ins, no hung window).

### Known limitations

- Cleartext HTTP/2 (`h2c`) is not supported; .NET's HTTP stack cannot negotiate
  it and downloads over plain HTTP continue to use HTTP/1.1.
- FTP covers downloads and the read-only directory listing only: no FTPS/SFTP
  and no recursive mirroring of a whole FTP tree.
- Right-to-left (RTL) layouts are not implemented: every surface, and the
  three text-measuring call sites, assume left-to-right order, so an
  Arabic/Hebrew/Farsi/Urdu UI is not offered. The five shipped languages are
  all left-to-right.
- Secondary dialog bodies and error wording remain English, and number, date
  and currency formatting is not locale-specific.
- The opt-in update check works but no public release feed is published yet;
  the owner sets the feed address in settings.

## [1.0.0] - Initial public parity build

First complete feature build. Gannet is a free, no-trial, no-telemetry Windows
download manager with IDM-compatible behavior, implemented clean-room from
public documentation only.

### Added

- **Downloads**: segmented HTTP downloads (1-32 connections), probe-then-run
  lifecycle, pause / resume / cancel / remove, per-row journaling under
  `%LOCALAPPDATA%\Gannet\journal`, crash-safe restore on startup, and a durable
  `downloads.json` store.
- **File Info dialog**: live probe with size and resumability, category
  suggestion, save-dir planning with collision hardening, connection selector,
  site login capture, and optional per-download proxy profile.
- **Queue & scheduler**: named queues, a concurrency gate, start/stop queue
  transport, daily and periodic schedules, retry caps, after-actions
  (exit/shutdown/sleep/hibernate/open-file/hang-up).
- **Categories**: folder-tree categories with per-category save directories,
  user-defined categories with extension masks, and extension-based routing.
- **Speed limiter and daily quota**: aggregate token-bucket limiter plus a
  byte quota per day with day-roll persistence.
- **Site grabber, batch wizard, import/export**: URL-template batch adds,
  URL-list import/export, and the grabber wizard with project persistence.
- **Browser integration**: MV3 extension plus a native messaging host for
  Chrome, Edge, Opera, and Firefox (separate Firefox build with a stable gecko
  id), per-browser registration from Options, media-panel format picking for
  HLS/DASH, typed stream detection, and AES-128 HLS and DASH downloaders (DRM
  is refused by design). Legacy Internet Explorer is documented as a
  clipboard / Add URL / `/d` fallback because it has no extension API.
- **Torrent listing**: strict metadata-only `.torrent` listing in a read-only
  dialog (no torrent engine, no tracker/peer contact, no payload download).
- **ZIP preview**: read-only archive listing via HTTP ranges without
  downloading file data.
- **Clipboard capture popup**: a non-activating, topmost OK/Cancel card
  (Enter/Esc work too) appears when the clipboard holds a new downloadable
  http(s) link; Cancel or Esc leaves no dialog or download row behind. The
  automatic file-type/site rules still gate the offer, the same copied URL is
  offered once, and **Options > General > Watch the clipboard** is the off
  switch.
- **Site Grabber thumbnails**: a List / Thumbnails view switch shows each
  crawled file as a tile. Images already downloaded to the project folder are
  decoded from disk with no network call; the rest are fetched one at a time
  under a 512 KiB cap with an 8 s timeout and a 256 px decode ceiling, then
  cached per project so reopening the view fetches nothing. SVG and animated
  formats are documented placeholders, and a failed fetch names the reason
  instead of showing a blank tile.
- **UI languages**: English, Spanish, German, French, and Russian ship as
  plain UTF-8 JSON catalogs in `local/`, selectable in
  **Options > General > Language**. A choice applies on **Save** and re-renders
  open windows without a restart (localized XAML attributes use
  `DynamicResource`, and runtime strings plus the tray menu refresh in place).
  English is the reference catalog and the fallback: a missing key, an empty
  value, or a damaged catalog falls back instead of showing a blank or a bare
  key. Main-window chrome, menus, toolbar, status line, row state/timeline
  labels, empty states, the Options dialog, and the tray menu are translated;
  built-in category names, queue names, and browser-integration diagnostics
  intentionally stay English as stable identifiers, and secondary dialog
  bodies and error wording remain English.
- **Tray, drop target, drag-out, clipboard monitor**, completion sound events,
  a custom themed appearance dialog, named queue column, and an options dialog
  covering startup, browser integration, file types, downloads, sounds, and
  IP/User-Agent defaults.
- **CLI**: the IDM-compatible slash-flag contract (`/d /s /p /f /n /a /q /h`)
  is strict and fail-closed, with invalid command lines rejected before any
  window, mutex, or signal.

### Changed

- HTTP/2 is preferred for origin negotiation with automatic HTTP/1.1 fallback.
- FTP downloads run on the same segmented engine as HTTP.
- Resume decisions are validated against a fresh probe, with an opt-in
  "ignore modification time changes" escape hatch.

### Security

- No trial gates, no license checks, no telemetry, no analytics, no crash
  reporting. Calls to the network are exactly the downloads the user started
  plus one optional, user-configured update check.
