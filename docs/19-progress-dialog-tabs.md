# 19 — Download Progress window: tabs (Info / Speed / On Completion) & shutdown

Status: **implemented; automated coverage green; sandbox verification scripted.**

Date: 2026-11-10. Baseline preserved: `22ff431` (resolution docs), `5eec2bf`
(topmost docs), `67eeed4` (resolver), FF-0013 stays owner-accepted.

## The brief

Add, to the window that opens when a download starts, the AB Download Manager
tabs:

- **Info** — what Gannet already showed (file, status, save-to, size/speed/time,
  resume, connection chips, delete-partial).
- **Speed** — Thread Count ("Use Global Settings") and Speed Limit ("Unlimited").
- **On Completion** — "Shutdown System On Completion", "Show Download Completion
  Dialog", and a second, queue-level "Shutdown When All Downloads Complete".
- Chevron at the bottom-left collapses the details area (only bar + actions stay).
- A 2-minute countdown confirmation before the OS actually powers off.

## What changed

**Window** (`src/Gannet.Shell/DownloadProgressDialog.xaml[.cs]`)
- Custom tab strip (`Info` / `Speed` / `On Completion`) with an accent underline
  on the active tab, content swap on click.
- **Info** tab = previous dialog layout (restart behaviour, progress canvas
  narrowed from 52 to 28 px, ConnectionDetails unchanged).
- **Speed** tab:
  - "Thread Count" / "Use Global Settings" pill switch. Switch on → the row
    follows Settings.ResolveConnectionsForUrl at fresh run time (exactly what
    Add URL does with `ResolveConnectionsForUrl`). Switch off → the
    `ThreadCountBox` (1/2/4/8/16/24/32) drives the row. Changes apply to the
    next run — same semantics as the global connection setting.
  - "Speed Limit" / "Unlimited" pill switch (default on). Switch off → numeric
    KB/s box (min 1, default 512) sets a per-download cap in `Row.SpeedLimitKbPerSec`.
- **On Completion** tab (toggles follow AB DM placement):
  - "Shutdown System On Completion" / Disabled|Enabled (armed per row).
  - "Shutdown When All Downloads Complete" / Disabled|Enabled (armed globally,
    `Settings.ShutdownWhenAllComplete`, persisted in settings.json).
  - "Show Download Completion Dialog" / Enabled|Disabled (per-row tri-state
    override of the global `ShowDownloadCompleteDialog`; `null` = follow global).
- Chevron toggle at bottom-left collapses TabStrip + TabPages (SizeToContent
  window shrinks to just bar + actions).
- Window `Title` now shows percent + filename live (updates every tick).

**Models & persistence** (`DownloadModels.cs`, MainWindow restore loop)

New additive persisted fields (older downloads.json files stay loadable;
absent => defaults): `ConnectionsUseGlobal` (bool), `SpeedLimitKbPerSec`
(int?, KB/s, null = Unlimited), `ShutdownOnComplete` (bool),
`ShowCompletionDialog` (bool?, null = follow global settings).

**Engine / download path** (`DownloadManager.cs`)
- Fresh-run options now resolve `ConnectionCount` via EffectiveConnections:
  `row.ConnectionsUseGlobal ? ResolveConnectionsForUrl(url, null) : row.Connections`.
- Options take two new pieces: `RateLimiters` (IReadOnlyList<RateLimiter>?).
  Global cap still runs as `RateLimiter`; the row cap, if set, is created per
  run & handed in as an additional `RateLimiter`. `SegmentedDownloader` applies
  *every* chunk through all limiters → global cap still applies on top.

**Completion dispatch** (MainWindow `ShowCompleteDialog` path)
- `ShowCompleteDialog` now honours the row override (`row.ShowCompletionDialog ?? global`).
- New `CheckShutdownOnCompletion(row)` fires on a genuine in-session
  completion edge only:
  - per-row arm: fires when this row reaches Completed.
  - queue arm: fires only when no row is in Probing/Running/Queued/Paused.
  - never on errors/cancels; restored historical rows never re-fire.
- The actual OS shutdown goes through **`ShutdownCountdownDialog`**
  (`ShutdownCountdownDialog.xaml[.cs]`): a topmost 120-second countdown bar
  with a large Abort button; only when the countdown reaches zero does Gannet
  exec `shutdown.exe /s /t 1`. Escape/Abort cancels (timer stops; no process ever created).
  If the user arms both, the per-download arm wins (first trigger closes the loop);
  one countdown at a time.

**Sizing sanity**: window is `NoResize` + `SizeToContent="Height"`; min width
520; collapse/expand works by collapsing TabStrip & TabPages rows (Row
definitions auto).

## Verification

- 493/493 Core tests, 0 warnings / 0 errors (Release).
- Sandbox smoke (`TestKit/Test-DialogsSmoke.ps1`, RUN-DIALOGS-TEST marker):
  drives `--smoke-dialogs-report` in the real packaged app — asserts progress
  dialog shown, both downloads complete (3 = Completed), completion dialog
  appears, screenshots written, and that the standard pause/cancel control
  row was not pushed off-screen by the rework. See
  `Results/Dialogs/dialogs-report.txt` + `progress.png` + `complete.png`.
- Tests A–G in MANUAL-TESTS.md cover the visual acceptance (tabs, toggles,
  shutdown attempts — never performed blindly; the 2-minute countdown has an
  Abort button).

## Explicit non-goals / limits

- Speed limit is KB/s only; no token-unit toggle.
- Thread-count changes (or Use-Global toggle) apply to the **next run**; HLS/DASH
  streams (which are single-connection) show the row value but can't exceed 1 connection.
- AB DM's per-download "Speed Limit" applies only to the file it's armed on; the
  global aggregate limit remains the user's master switch and cannot be bypassed.
- Shutdown countdown length (120 s) and method (`shutdown.exe /s /t 1`) are fixed;
  Gannet never escalates to `/f`.
- Settings panel for the new queue-level arm lives on the On Completion tab itself,
  not in Options.
