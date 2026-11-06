# ReaDM changelog

All notable changes to ReaDM are documented here. The format is
[Keep a Changelog](https://keepachangelog.com/) and this project follows
semantic versioning.

This changelog is bundled with the installer and shown in-app from
**About ReaDM → View changelog**.

## [Unreleased] - 2026-11-05

### Added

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

### Fixed

- **Quota day-roll no longer releases manual pauses.** When the daily (or
  hourly) transfer quota window rolls over, the scheduler resumes only the rows
  the quota itself stopped. Rows you paused by hand, and rows waiting for a
  browser confirmation click, stay paused. A manual pause is also remembered
  across a restart, so it can no longer be silently released on the next roll.
- **Startup restore keeps row states exactly.** Completed, cancelled and failed
  rows restore to their own states (a restored failed row keeps its error
  message), and no completion or failure sound is replayed for restored rows.

### Known limitations

- Cleartext HTTP/2 (`h2c`) is not supported; .NET's HTTP stack cannot negotiate
  it and downloads over plain HTTP continue to use HTTP/1.1.
- FTP covers downloads and the read-only directory listing only: no FTPS/SFTP,
  no FTP through a proxy, and no recursive mirroring of a whole FTP tree.
- Right-to-left (RTL) layouts are not implemented: every surface, and the
  three text-measuring call sites, assume left-to-right order, so an
  Arabic/Hebrew/Farsi/Urdu UI is not offered. The five shipped languages are
  all left-to-right.
- Secondary dialog bodies and error wording remain English, and number, date
  and currency formatting is not locale-specific.
- The opt-in update check works but no public release feed is published yet;
  the owner sets the feed address in settings.

### Added

- **Special keys**: **Options > General > Keys** opens a focused editor for
  the two browser link-click modifiers. **Force download** defaults to Ctrl,
  **let the browser download** defaults to Alt, and each can be moved among
  Ctrl, Shift, Alt and None. The dialog prevents an equal non-None pair,
  persists the choice in `settings.json`, and the Chromium and Firefox
  connectors honor it (prevent wins when both match); the temporary Firefox
  package ships the same `special-keys.js` as the Chromium connector.
- **Temporary folder**: the read-only temporary-folder row is now editable
  with **Browse** and **Default**. A blank value means `%LOCALAPPDATA%\ReaDM`;
  a valid absolute path is created and used for new crash journals and
  stable HLS/DASH work directories. An invalid or unwritable folder falls
  back to the default instead of failing a download. Existing rows keep
  their recorded journal paths.

## [1.0.0] - Initial public parity build

First complete feature build. ReaDM is a free, no-trial, no-telemetry Windows
download manager with IDM-compatible behavior, implemented clean-room from
public documentation only.

### Added

- **Downloads**: segmented HTTP downloads (1-32 connections), probe-then-run
  lifecycle, pause / resume / cancel / remove, per-row journaling under
  `%LOCALAPPDATA%\ReaDM\journal`, crash-safe restore on startup, and a durable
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

## [Unreleased]

- Opt-in update check against a user-configured static release feed (the
  public feed address is not published yet; see documentation).
