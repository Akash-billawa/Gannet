# 18 — Download File Info: persistent always-on-top behavior

Status: **implemented; OS-level verification green in the Windows Sandbox;
final human acceptance pending.**

Date: 2026-11-10. Baseline preserved: `67eeed4` (shared resolver),
`22ff431` (resolution docs), `850a529` (FF-0013 activation fix),
`595aa3d` (owner acceptance docs). 493/493 Core tests still green.

## The defect, precisely

Download File Info is shown with `ShowDialog()` and was previously only
*activated* on open (the FF-0013 `850a529` fix restores and activates
Gannet before the browser-triggered dialog opens). Once the user switched
to another application, the dialog sank behind it in z-order like any
normal window — it was not a persistent floating download dialog.

## The fix (smallest correct change)

`FileInfoDialog` now carries `Topmost="True"` in XAML
(`src/Gannet.Shell/FileInfoDialog.xaml`). WPF maps that to `WS_EX_TOPMOST`
for the lifetime of the window:

- set before first paint (XAML-time), independent of show path;
- kept forever — no code path clears it, no deactivation handler exists,
  no activation timer, no focus-stealing loop;
- applies to **every** creation path (Add URL, basket drop, browser
  capture, direct/redirected downloads, landing-page downloads — they
  all construct the same `FileInfoDialog`);
- keyboard focus is never forced back; normal applications keep their
  input, the dialog stays *visually* above them;
- closed normally (Cancel/Start/Add Later/close) — WPF destroys the HWND,
  so no orphan topmost window remains.

No other window became topmost. The main Gannet window is unchanged;
`DropTargetWindow` keeps its pre-existing (separate) topmost policy.

The previously implemented positioning work is untouched:
`OnSourceInitialized` still clamps the window to the nearest-monitor work
area (`WindowWorkArea`), so a topmost dialog cannot render off-screen
either. Closing/cancel paths unchanged; eager adoption unchanged;
Add Later/Cancel unchanged; resolver untouched.

## Verification

### Automated, in the packaged app (smoke)

`MainWindow.AutoSmokeAddDialog` now records `TOPMOST_AT_SHOW` and
`TOPMOST_AFTER_CLOSE` — assertions on the real dialog instance in the real
packaged build, written into the `--smoke-add-report` report.

### OS-level, in a fresh Windows Sandbox (`TestKit/Test-Topmost.ps1`)

With the dialog held open (eager-hold path, `--smoke-eager-hold-ms`), the
script launches Explorer and Edge and asserts with Win32:

- dialog HWND has `WS_EX_TOPMOST` (GWL_EXSTYLE) — **PASS**
- dialog rect fully within the primary work area — **PASS** (`500,132-1020,643`)
- dialog is above Explorer in the z-order — **PASS** (dialog z=2, Explorer z=8)
- dialog is above Edge in the z-order — **PASS** (Edge brought to foreground at 09:15, dialog stays z=2 vs Edge z=8)
- Notepad — **SKIPPED** (the sandbox base image ships no Notepad)

Evidence: `Gannet-Manual-Testing/Results/Topmost/topmost-report.txt`
(session log lines prefixed `topmost:` in `Results/sandbox-session.log`).
Package rebuilt from this tree: `Results/Gannet-Portable-topmost.zip`,
477 entries, SHA-256
`31E3F796079FE22BCA060DD77B4EE6EC2FCC2F10F453A3301032A0E77764874C`.

Also re-verified in the same session: the full resolver smoke suite
stays **RESULT=pass** (18/18) — the always-on-top change does not regress
the shared resolution engine.

### What remains for the human (Tests A–G in MANUAL-TESTS.md)

- Edge (Test A), File Explorer (Test B), Notepad (Test C),
  multi-application switching (Test D), multi-monitor (Test E — the
  sandbox is single-monitor), close/reopen behavior (Test F), multiple
  simultaneous dialogs (Test G) — all recorded as **owner-manual** in
  the sandbox or on the owner's machine. Multi-dialog z-order follows
  from the shared XAML policy (each created dialog is independently
  topmost) but is not visually witnessed here.

## What this does *not* do

- Does not make the main window topmost.
- Does not re-activate the dialog on deactivation (no focus theft).
- Does not change downloads, queues, resolution, or the accepted resolver.
- Does not claim OS-verified multi-monitor or multi-dialog behavior.
