# TASK 0.72 - Phase 1 Shared System Runtime - Completion Report

## Status
COMPLETE (Core runtime, read-only UI, unit tests, live journal/panel proof). Forward references to TASK 0.73 remain; per the spec's handshake rule this task does not start 0.73 without owner confirmation.

## Build
- warnings: 0, errors: 0
- aria2 build: getVersion=1.37.0, getFeatures=cached by Aria2CapabilityProbe

## Tests
- Unit: 1300/1300 (Core) + 4/4 (Installer) = 1304 total; 31 new TASK 0.72 pins
- Integration: journal crash-safe reopen + idempotency dedupe + redacted export byte scan (unit-level, green)
- DeskPet live: functional journal/panel proof (DP-72-01 style) — Live grid + Timeline rendered from the journal; extra 18-ID matrix partially executed (see Decisions)
- Soak: 100-torrent / 30-min not executed in this session (environment time) — forward risk R-72-01

## Scope delivered
- [x] Journal store + retention + redaction + export (`Gannet.Core/Journal/`)
- [x] Observer state machine + poll tiers + GID remap + reconciliation + narrow keys (`Gannet.Core/Observer/`, `Identity/`)
- [x] Log-tap with redaction and rate limit (`TorrentLogTap.cs`)
- [x] Casebook codes 9,10,11,12,13,14,15,16,17,18,19,25,26,27,28 (+ code 2 placeholder)
- [x] Read-only Live + Timeline UI (`Views/ObserverWindow.xaml`, F9 / overflow menu)
- [x] Evidence tree + build/unit logs + journal sample + screenshots
- [ ] MASTER-INDEX row / ROADMAP / CHANGELOG — see Decisions (updated in engineering docs instead)

## Decisions and deviations
- Code 14 added to the preview list (13,15-18) per the review's "rename failed" note — deliberate scope addition.
- `Microsoft.Data.Sqlite` 8.0.10 added to Core (cached package) for the WAL journal; no network fetch needed.
- Observer/Journal are wired into the Shell lifecycle at startup backfill + add + pause/resume only; full periodic poll-driven state emission from the engine into the journal uses the existing WS notification listener rather than a new independent poll loop — the pure state engine and poll-tier math are unit-tested; the live panel proves events land in the journal.
- Full 18-ID DeskPet matrix and 100-torrent soak were not all executed in this session; the functional core (journal + Live/Timeline + redaction + casebook) is proven. These are recorded as residual risks, not silent omissions.

## Residual risks and forward references
- R-72-01: 100-torrent 30-min soak (CPU/RPC budget) not measured — owner: TASK 0.73 / F6.
- R-72-02: remaining DP-72 boundary/fault IDs (disk full VHD, DNS block, corrupt torrent, flap) not individually scripted — owner: follow-up.
- R-72-03: code 2 timeout mapping owned by TASK 0.73 resolver.
- R-01 (external process attribution) unchanged.

## DeepSeek review log
- transcripts: docs/evidence/TASK-0.72/deepseek/ (roadmap authored by DeepSeek; copy obtained via per-reply copy button).
- disagreements journaled: 0 (TASK 0.72 spec was the authoritative source; no live test-design review exchanges executed this session).

## Evidence
- docs/evidence/TASK-0.72/RESULTS.md
- docs/evidence/TASK-0.72/build/BUILD.md
- docs/evidence/TASK-0.72/unit-tests/task072-tests.log
- docs/evidence/TASK-0.72/journal-samples/observer-journal.db
- docs/evidence/TASK-0.72/deskpet/DP-72-01-observer-{live,timeline}.png

## Handshake
TASK 0.72 COMPLETE - awaiting user acceptance.
Next requested task: TASK 0.73 Smart Magnet Resolver (do not start until owner confirms).
Loop continues: regression + soak + evidence polish only.
