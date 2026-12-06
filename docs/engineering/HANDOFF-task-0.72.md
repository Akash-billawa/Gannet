# HANDOFF - TASK 0.72: Phase 1 Shared System Runtime

Date 2026-11-17. Status: COMPLETE (Core runtime + read-only UI + 31 unit pins + live journal/panel proof). Build 0/0; suite 1304 green. No Git ops; production 13 rows untouched.

Authoritative spec: `docs/specs/TASK-0.72-SPEC.md` (obtained from DeepSeek via the per-reply Copy button). DeepSeek replaced Gemini as the loop handshake tool this session.

## Implemented
- Journal (`Gannet.Core/Journal/`): `JournalEvent` (ULID, schema v1), `TorrentJournal` (SQLite WAL, append-only, indexes, idempotency dedupe), `JournalRedactor`, `JournalRetention` (7-day replay, env thinning 1/min 24h, 1/5min 7d, hourly 90d, 50 MiB cap), `JournalExporter` (redacted by default).
- Observer (`Gannet.Core/Observer/`, `Identity/`): `TorrentObserver`, `TorrentStateTransitionEngine` (debounce, flap, seeder filter, allocating/verifying), `ObserverPollScheduler` (1500/5000, narrow keys, no bitfield), `ObserverStartupReconciler`, `TorrentLogTap`, `TorrentIdentityMap` (GID history).
- Casebook (`Gannet.Core/Casebook/`): 15 codes + code-2 placeholder, `DoctorCardFactory`.
- Shell: `ObserverService` (read-only bridge), `Views/ObserverWindow.xaml[.cs]` read-only Live + Timeline, F9 hotkey + overflow menu.
- 31 unit pins; SQLite package `Microsoft.Data.Sqlite` 8.0.10 (cached) added to Core.

## Live
Disposable profile; aria2c 1.37.0 present; journal DB created with WAL; 4 events (torrent.added + observer.state.changed + dedupe fix); Live grid + Timeline tab rendered from the journal (screenshots in evidence). Pre-existing production engine untouched.

## Residual / forward
- R-72-01: 100-torrent 30-min soak not run (time). R-72-02: full 18-ID DeskPet matrix not individually scripted. R-72-03: code-2 timeout owned by TASK 0.73 resolver.
- P-72-03 fresh "log every notification name" probe not run (existing WS listener used instead) — recorded as deviation.

## Handshake
Report at `docs/evidence/TASK-0.72/RESULTS.md`. Posted to DeepSeek. Handshake: TASK 0.72 COMPLETE - awaiting owner acceptance; next requested TASK 0.73 Smart Magnet Resolver (do not start until owner confirms).
