# Torrent v1 — Implementation Pass 3

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

This pass continues the corrected-core work without claiming acceptance. It
adds the next user-visible pieces and records architecture limits honestly.

## Baseline

- Core tests before pass: **635/635**
- Current Core tests after pass: **635/635**
- Release build: **PASS**, 0 errors / 0 warnings
- This pass does not claim AT-01 to AT-14 complete.

## Implemented in this pass

### Probe hint and cancellation ownership

- Added a 45-second pending-state hint path for magnet probes.
- Added a 5-minute hard timeout path in the dialog.
- The hard timeout stops the owned magnet probe attempt and hides action
  controls.
- The dialog shows retry and keep-waiting actions after 45 seconds.
- The old .NET token is wired into the child process.
- Closing the file-info dialog cancels its magnet probe.

This is still **partial**, because shared-engine RPC forceRemove does not exist.

### Tracker serialization

- Multiple fallback trackers are serialized as one comma-separated list.
- Excluded trackers are serialized and still respect private-torrent suppression.
- This aligns with aria2's split-on-comma behavior observed from shipped helper usage.

### Add URL preflight + duplicate guard

`FileInfoDialog` now refuses magnet Start when any of the following is true:

- empty or stale magnet selection,
- no selected sizes,
- missing/invalid selections,
- traversal components,
- illegal characters or reserved Windows names,
- target folder unavailable,
- not enough free space after reserve,
- FAT32 4 GiB restriction,
- magnet infohash already present in `DownloadStore.Load()`.

### Retry/cancel UI

- Added keep-waiting action in the resolution action area.
- Keep-waiting hides the action and leaves retry available to the user.
- Timeout hides generic resolution state and exposes retry.

## Not implemented / blocked

- `.onBtDownloadComplete` / `.onDownloadComplete` event split: **NOT IMPLEMENTED**
- `bt-remove-unselected-file` opt-in and per-torrent confirmation flow:
  **NOT IMPLEMENTED**
- Open folder / Add trackers / Download again duplicate UI actions:
  **NOT IMPLEMENTED**
- Duplicate menu actions in row context menus: **NOT IMPLEMENTED**
- Apply-scope badges and restart-bar UI: **NOT IMPLEMENTED**
- Engine restart with same-job resume: **BLOCKED**
- Overall limits across separate per-job processes: **NOT IMPLEMENTED**
- Metadata cache integration: **NOT IMPLEMENTED**
- JWT/token/passkey redaction across logs and exports: **NOT IMPLEMENTED**
- AT-01 to AT-14 against packaged app: **NOT RUN**
- Packaged installer verification for this code: **NOT BUILT**

## Architecture decision

`docs/evidence/torrent-v1/engine-architecture-decision.md` compares per-job and
shared-engine options and records why the current app cannot truthfully apply
global/long-lived Live settings across independent child processes.

The long-lived engine remains a spec-relevant alternative requiring owner
acceptance or implementation; it is not hidden behind settings labels.

## Current safe claims

- Explicit Start remains default.
- Private torrent trackers are not injected into Gannet jobs.
- Full-file-delete behavior for unselected files is not enabled.
- No user file is deleted by this implementation.
- No release or completion claim is made.

## Current blockers for v1 completion

1. Duplicate actions implementation.
2. Payload completion vs seeding completion events.
3. `bt-remove-unselected-file` guard and confirmation UI.
4. Engine architecture applying apply-scope rules.
5. AT-01 to AT-14 packaged-app fixtures.
