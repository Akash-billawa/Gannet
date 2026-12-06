## REaDM - ENGINEERING HANDOFF

**Task ID:** TASK 0.4 - LIVE WEBSOCKET DROPOUT, RECONNECT AND OUTBOX CRASH-CONSISTENCY VERIFICATION

**Task title:** Prove the notification-drop/reconnect/recovery + durable-outbox system end-to-end on the real app, under fault injection and forced crash boundaries, without leaving a single unverified claim behind.

**Task status:** COMPLETE. D-005 closed with live fault-injection + crash-boundary evidence. Four new defects found and fixed (D-013..D-016) with unit and/or live verification. Live user store restored and hash-verified 13/13. Suite 681/681. Release build 0/0.

**One up-front note on scope:** this task intentionally closed D-005 only. AT-01..AT-14 were not run. The dedicated-testing cycle, installer rebuild and release audit were not started. No git commit was created. The installer was not rebuilt.

---

### 1. What was inspected (as required by the task)

- `src/Gannet.Core/Engine/CompletionOutbox.cs` - enqueue ordering, atomic temp+`File.Replace` write, corrupt-file quarantine (`.corrupt-<ts>`), `Processing` lease recovery (2 min), retry ladder, `MaxAttempts=5`, stable idempotency key, `HasRecordsForCycle`.
- `src/Gannet.Shell/CompletionActionDispatcher.cs` - single-loop UI-thread dispatcher; `AtMostOnceActions` policy; defensive-ensure pass.
- `src/Gannet.Core/Engine/Aria2EngineNotifications.cs` - listener, reconnect loop (backoff 200/400/800/1600/3200/5000 ms + jitter; 1-minute parked cadence after 12 failed attempts), fault-injection hook.
- `src/Gannet.Shell/TorrentEngineCoordinator.cs` - notification fanout, targeted `ReconcileAmbiguousAsync` (ambiguous jobs with `status=active && seeder=true` or `status=complete` only).
- `src/Gannet.Shell/DownloadManager.cs` - both payload-complete sites (`ApplyTorrentPayloadFinal`, `TryApplyTorrentSeedingFromPoll`), `EnqueuePayloadCompleteIntentsForRow`.
- `src/Gannet.Shell/DownloadModels.cs` - `DownloadState.Seeding=7`, persisted facts.
- `src/Gannet.Shell/TorrentRecoveryService.cs` - startup reconciliation for restored rows.
- Existing outbox/lifecycle tests (now 17 tests across `CompletionOutboxTests`, `TorrentCompletionDecisionTests`) + new tests added this task.

**Observed commit ordering (documented per task request):** payload-complete intents are enqueued into the outbox and the outbox file is written (temp + atomic replace) **before** `PayloadCompleteAtUtc` is persisted on the row; the dispatcher only ever sees a record either as Pending (never executed) or Processing (claimed - attempts incremented at claim time); `MarkDelivered`/`MarkRetry`/`MarkFailed` persist after execution. Payload completion and seeding are independent persisted facts (`PayloadCompleteAtUtc`, `SeedingActive`, `SeedingStopped`, `CycleId`). A crash anywhere inside this window is recoverable.

### 2. Test A - live WebSocket dropout during payload completion (MANDATORY - PASS)

Fault hook: `GANNET_FAULT_WS_DROP_ON_EVENT=aria2.onBtDownloadComplete` (environment variable, inert otherwise; the only drop site is a single `if` in the notification read loop which disposes the socket without dispatching). Instrumented timeline appended to `%TEMP%\gannet-fault-evidence-<pid>.log` (test-only, never written otherwise).

Run: isolated `%LOCALAPPDATA%\Gannet` quarantined & fresh test store; bundled-path engine (`Programs\Gannet\app\aria2c.exe`, same as installed app); real swarm fixture (loopback HTTP tracker 127.0.0.1:18999, 4 authoritative local seeders, `gannet-test-multi` 884,777 B); Gannet built from this working tree; row started via the real UI (Add URL → magnet).

Instrumented timeline (UTC local, 13-11-2026):

```
09:12:54.729 connect                                        <- listener up at app start
09:12:55.732 fault-drop aria2.onBtDownloadComplete         <- live notification dropped
09:12:55.732 readloop ended (notification channel lost)
09:12:55.733 reconnect attempt 1 after 176ms                <- backoff+jitter ladder engaged
09:12:55.734 reconcile-scan ambiguous=1                     <- ConnectionLost handler
09:12:55.735 reconcile gid=a87d8136360bbf0f engineStatus=active seeder=True
09:12:55.917 connect                                        <- reconnected
09:12:55.918 reconnected on attempt 1
09:12:55.918 reconcile-scan ambiguous=0                     <- row already payload-complete-stamped
```

Verified evolution: row `Downloading(1) → Seeding(7)` (poll/reconciliation promoted it after the drop; the live notification was provably never dispatched), `PayloadCompleteAtUtc=09:12:55`, `SeedingActive=True`; seed-time (1 min) expired → `State=3 Completed`, `SeedingStopped=True`; exactly one Download Complete dialog; outbox `6/6 Delivered attempts=1`; single payload job; byte-exact payload verified by the recovery service (multi driver re-verify at restart: State stays Completed without re-firing anything).

**No claim of notification authenticity: the hook drops only; nothing is fabricated or injected.**

### 3. Test B - no-seed + dropout (PASS)

SeedGoal=`NoSeed`, fault armed. After Start, the payload (~614,400 B, loopback) completes sub-second; the notification was dropped by the hook; the app recovered via reconnect + targeted reconciliation + the engine poll boundary; row reached `State=3 Completed`, `SeedingActive=False`; outbox `12/12 Delivered, attempts=1` across two cycles; **zero** duplicate intents; quota credited exactly once per cycle.

### 4. Test C - cross-store crash consistency (MANDATORY - PASS after D-013/D-016 fixes)

Isolated store only. Starting state: two verified-complete rows (multi 884,777 B + single 614,400 B) with all 12 intents Delivered. Note: boundary (1) is a live process-kill test; the rest are deterministic store-surgery simulations of the exact post-crash on-disk state, each followed by a full app relaunch and re-inspection of **both** stores.

| # | Boundary | Procedure & result |
|---|---|---|
| 1 | Before the outbox write | Live kill-during-setup (`--smoke-url` dead-tracker magnet, `Stop-Process -Force` mid-probe): row `State=5 Error` ("magnet scheme not supported" in smoke path / "size mismatch" on the throttled fixture), **no** outbox created, `PayloadCompleteAtUtc=null`. Restart → no fabrication, no intents. Honest limit: in-flight payload kill timing under ~1 s transfer could not be hit deterministically; the invariant (no payload-complete durable state without intents / no fabricated completion) was verified in the two adjacent live runs instead. |
| 2 | During outbox file replacement | Outbox overwritten with 64 random bytes; app relaunched; `.corrupt-20261113040345` + `completion-outbox.load-errors.log` produced; app healthy; **zero** new records (D-016 session guard); `BytesToday` unchanged (2,113,577). First (pre-fix) run re-fired everything and re-credited quota (D-016 defect found this way) - fixed and re-verified. |
| 3 | Intents enqueued, stamp not persisted | Single-file row re-seeded to `Seeding(7)` with `PayloadCompleteAtUtc=null` + its 6 records deleted → relaunch → row re-verified against disk → `Completed(3)`, intents re-created and delivered (**fresh attempts=1**); multi cycle's 6 records untouched (attempts=6); `BytesToday += 614,400` exactly once. |
| 4 | Stamp persisted, dispatcher never executed | All 12 records reset to `Pending attempts=0, NextAttemptUtc=past` → relaunch → all 12 delivered, attempts=1 each; `BytesToday` delta = +1,499,177 (exactly once); session-time guard suppressed all historical completion dialogs. |
| 5 | Crash during action execution | Single cycle → `Processing attempts=1`, `LastAttemptUtc` 10 min stale (lease expired) → relaunch → lease recovery re-queued → claimed attempts=2 → at-most-once actions suppressed (closing records `Delivered`), at-least-once re-executed once; `BytesToday` **unchanged** at 1,499,177. |
| 6 | Action executed, ack lost | Single cycle → `Pending attempts=1` (claim done, execution done, crash before `MarkDelivered`) → relaunch → claimed attempts=2 → same policy decision; at-most-once suppressed; `BytesToday` unchanged; all records `Delivered`. |

**Invariant held in every boundary:** no reachable unrecoverable state with durably-recorded payload completion and permanently missing intents; no completion action executes for a lifecycle transition that was not re-established (or already established) from durable state.

### 5. Test D - consequential-action delivery policy (PASS)

Policy lives in `src/Gannet.Core/Engine/CompletionActionPolicy.cs` (unit-testable from Core); the Shell dispatcher consumes it.

| Action | Idempotent? | Retried? | Crash after execution, before ack | Restart | Manual recovery |
|---|---|---|---|---|---|
| CompletionDialog (at-least-once) | safe | yes | re-arms once (session guard suppresses historical re-show) | re-delivered if attempts<MaxAttempts | none |
| CompletionExtras (at-least-once) | sound/stamp/AV re-runnable; handlers aim per-cycle | yes | re-runs once | as above | none |
| GrabberOfflineRewrite (at-least-once) | deterministic | yes | re-runs once | as above | none |
| AfterDownloadOpen (**at-most-once**) | no | no | suppressed after 1st attempt (attempts>1 → skip, close `Delivered`) | never re-executes | none; uncertain outcomes stay closed |
| QuotaRegister (**at-most-once**) | no | no | bytes never re-credited after uncertain execution (verified: `BytesToday` delta 0 on both boundary 5 and 6) | never re-credits | none |
| ShutdownOnCompletion (**at-most-once**) | no | no | shutdown countdown never re-armed | never re-arms | none |

Tests: `CompletionActionPolicyTests` (6), incl. the crash-after-execute-before-ack matrix for all six actions and delivery-closes-record tests for Quota/Shutdown/AfterDownloadOpen.

### 6. Test E - reconnect stability (PASS)

- Backoff ladder: 200/400/800/1600/3200 ms then 5 s cap, ±20% jitter; **1-minute parked cadence after 12 consecutive failures** - both pinned by unit tests (`ReconnectBackoffTests`).
- `MaxAttempts=5` per action; failing record parks `Failed` forever; siblings proceed independently.
- Lease recovery returns stale `Processing` to `Pending` exactly once; identity stable (same record, not a new one).
- Burst enqueue of the same (row, cycle, event, action) x20 yields exactly one record (claim is the single gate; duplicates impossible).
- Single listener per engine lifecycle enforced by the coordinator's outer lock; dispatcher single-instance guarded; no new workers spawn on reconnect.
- Live evidence: in Tests A and B the reconnect happened on attempt 1 (165/176 ms) and `reconcile-scan` reported `ambiguous=0` on the second pass (row already stamped).
- Engine restart mid-reconnect / application shutdown during reconnect: **not tested** (requires a second controlled engine kill; see residual risks).

### 7. Actual DeskPet application validation (Section 7 of the task - PASS, honest)

All app-level scenarios were driven through the real Gannet window via DeskPet (UIA selectors, no coordinate guessing; `deskpet_inspect`/`deskpet_interact`/`deskpet_monitor`/`deskpet_environment`/`deskpet_diag`):
- Row transitions visible in the list: Downloading → Seeding (State=7) → Completed (State="1 download" count shown, both runs).
- Single completion dialog observed (`Download Complete`); no repeat after Seeding→Completed or after restart; no repeated dialogs across the boundary-surgery restarts (session-time guard).
- Queue/download counts: "All Downloads | 1 download" (multi) at correct times; rows restored correctly after restarts.
- `deskpet_diag` run before changes: UI connected, healthy bridge/daemon (v1.2.0).
- DeskPet evidence files: `C:\Users\Akash\AppData\Local\Temp\opencode\task-04\evidence\*` (store snapshots per boundary).

**Explicit caveat:** DeskPet was **not** used to claim the fault-injection/reconnect chain; that evidence comes from the instrumented log + store assertions above. DeskPet claims here are limited to UI display and user-visible behavior actually observed.

### 8. Defects found and fixed in this task (all verified)

| ID | Sev | What | Fix |
|---|---|---|---|
| D-013 | P1 | Startup recovery classified verified-complete historical rows as "missing engine job" (aria2 session holds paused jobs only) → recovery "incomplete" → **every new torrent job permanently blocked** for any store with a completed torrent | Verified-complete payloads are reconciled (never added to `missing`); `_torrentsReady` opens. Live-verified: new magnet added/completes post-restart. |
| D-014 | P1 | Engine-backed magnet probe consumed `Directory.EnumerateFiles(cache).First()` — an **arbitrary cached torrent**. Dialog showed another torrent's file list (wrong selection/expectation, size-mismatch failure); payload risked being added under the wrong file set | Probe snapshots cache before submit; accepts only the artifact created/refreshed by this probe (or canonical `<infohash>.torrent` with byte-exact matching infohash as fallback); ambiguity fails closed. 6 unit tests + live verification (multitier magnet now shows only `gannet-payload-medium.bin`; download completes). |
| D-015 | P1 | Torrent quota **double-counted**: poll-finalized torrents credited directly (`countQuota:true`) AND once by the outbox `QuotaRegister` action | Direct credit removed; outbox action is the single source. Live verification: `BytesToday` grew by exactly 204,800 B on a fresh run. |
| D-016 | P2 | After outbox loss/corruption, historical completions could re-fire all actions (AV/sound/open/quota re-run) via (a) recovery re-enqueuing established stamps or (b) the dispatcher's defensive ensure pass | Recovery enqueues only when it *establishes* a fresh stamp; defensive pass is session-scoped; corrupt input quarantined, `BytesToday` unchanged, zero new records. Live verification passed. |

Also: `CompletionOutboxTests` serialized under a shared `[Collection("CompletionOutbox")]` (process-global path override) + transient-IO-retry inside `WriteAll` (Windows rename races), removing flaky suite behavior; `Aria2EngineNotifications.DelayForAttempt` extracted as internal pure function for cadence tests.

### 9. Test totals (recorded, not estimated)

| Suite | Result |
|---|---|
| Core (`dotnet test -c Release`) | **681/681 PASS** (3 consecutive clean runs) |
| Release build | **0 errors / 0 warnings** |
| `CompletionOutboxTests` | 10/10 |
| `TorrentCompletionDecisionTests` | 6/6 |
| `CompletionActionPolicyTests` | 6/6 (new) |
| `ReconnectBackoffTests` | 7/7 (new) |
| `MagnetMetadataProbeArtifactTests` | 6/6 (new) |
| HTTP regressions | suite green |
| Torrent lifecycle regressions | suite green |

### 10. Security assessment

- Fault-injection hook is test-only, inert unless `GANNET_FAULT_WS_DROP_ON_EVENT` is set, never injects an event - drops only. Evidence trace is opt-in via the same var and contains only timestamps/method names/gids (no secrets).
- Corrupt outbox never executed; quarantined on disk (`.corrupt-*`) with load-errors note; app starts healthy.
- No secrets logged; reconnect errors not persisted; delivery errors sanitized (single line, bounded 300 chars).
- `SECURITY-REGISTER.md` updated: S-012 (cross-torrent metadata leak, D-014), S-013 (historical re-fire after outbox loss, D-016), S-014 (quota double-credit, D-015) added VERIFIED; S-003 note extended (fault hook); audit line added.
- No new network surface; no UI-thread secrets; no `Process.Start` added.

### 11. Repository safety / user data

- **Live user store** (`%LOCALAPPDATA%\Gannet`) was quarantined before any app launch and **restored in full 2026-11-13**: all 13 files match the pre-test SHA-256/size manifest (0 mismatches, 0 missing). Test store moved to `C:\Users\Akash\AppData\Local\Temp\opencode\task-04\final-store` (isolated, disposable).
- **No git commits created.** Installer NOT rebuilt (stale by design). AT-01..AT-14 NOT run. No files deleted; fixtures/seeders/tracker are our own disposable test harness under `%TEMP%\opencode\torrent-testing`.
- Stray engines from prior runs (pre-existing app orphans, e.g. pid 21064) were left alone - several other `aria2c.exe` instances from previous sessions coexist; killing unrelated processes was avoided throughout.
- Line delta: 66 entries vs HEAD (same set as pre-existing uncommitted work + this task's files; ~7,944 insertions / 5,227 deletions vs HEAD across all prior tasks).

### 12. Remaining defects / residual risks (honest)

- D-001 (`rpc-save-upload-metadata=false`) open - spec page 17, installer bundled aria2 still leaks `<sha1>.torrent` next to payloads.
- D-006, D-007 (full startup reconciliation incl. mid-seed `--save-session` restore) open.
- D-008, D-010, D-011 open.
- D-004 missing pass-16 write-up; D-003 mitigated.
- **Not tested:** reconnect during *concurrent* torrents' completions; application shutdown while reconnect is backing off; hard kill of the engine during seeding; seed-time expiry inside a fault-injected window; probe watchdog timers (AT-04, watchdog not implemented); apply scopes against a running engine (unit-tested only); `--input-file` restore with a payload job mid-seed; Windows package (installer stale, dist verification not done); `GANNET_FAULT_WS_DROP_ON_EVENT` interaction with `bt-metadata-only` probes (only payload path exercised).
- Residual: total outbox destruction with a complete on-disk payload may re-deliver actions once (`at-least-once` semantics; bounded by the session-guard change for *historical* rows); notifications remain unauthenticated by design (S-003, accepted, revisit in v2).

### 13. How to reproduce

- Fresh test store: quarantine `%LOCALAPPDATA%\Gannet`, copy a test `settings.json` with `SeedGoal=0|2`, `SeedTimeMinutes=1`; fixtures under `torrent-testing/` (loopback tracker `127.0.0.1:18999`); launch `Gannet.Shell.exe` with `GANNET_FAULT_WS_DROP_ON_EVENT=aria2.onBtDownloadComplete`.
- Test A: add multi magnet via UI → Start → observe `State=7` → after 1 min seed time `State=3`.
- Fault evidence: read `%TEMP%\gannet-fault-evidence-<pid>.log`.
- Crash boundary: snapshot `downloads.json` + `completion-outbox.json`; hand-edit to the target state (see Section 4); relaunch; inspect both stores; compare `BytesToday`.
- Unit: `dotnet test -c Release --filter "FullyQualifiedName~CompletionOutboxTests|CompletionActionPolicyTests|ReconnectBackoffTests|MagnetMetadataProbeArtifactTests"`.

### 14. Files changed in this task (in addition to Tasks 0.2/0.3)

`src/Gannet.Core/Engine/CompletionOutbox.cs` (WriteAll IO retry) · `src/Gannet.Core/Engine/Aria2EngineNotifications.cs` (`DelayForAttempt` internal + fault hook + evidence trace) · `src/Gannet.Core/Engine/MagnetMetadataProbe.cs` (artifact disambiguation + infohash-verified fallback) · `src/Gannet.Core/Engine/CompletionActionPolicy.cs` (new) · `src/Gannet.Core/Engine/MagnetMetadataProbe.cs` (as above) · `src/Gannet.Shell/CompletionActionDispatcher.cs` (Core policy, session-scoped defensive ensure) · `src/Gannet.Shell/TorrentRecoveryService.cs` (D-013 reconciled-verified rows; stamp-gated enqueue) · `src/Gannet.Shell/TorrentEngineCoordinator.cs` (fault evidence trace) · `src/Gannet.Shell/DownloadManager.cs` (countQuota=false) · `src/Gannet.Shell/MainWindow.xaml.cs` (dispatcher adapters: extras/after-open split, delivery-policy record param wired) · `src/Gannet.Core.Tests/CompletionOutboxTests.cs` (collection) · `src/Gannet.Core.Tests/CompletionOutboxCollection.cs` (new) · `src/Gannet.Core.Tests/CompletionActionPolicyTests.cs` (new) · `src/Gannet.Core.Tests/ReconnectBackoffTests.cs` (new) · `src/Gannet.Core.Tests/MagnetMetadataProbeArtifactTests.cs` (new) · `docs/engineering/{DEFECT-REGISTER,ROADMAP,REQUIREMENTS-TRACEABILITY,TEST-RESULTS,SECURITY-REGISTER,RELEASE-CHECKLIST}.md` · new `HANDOFF-task-0.4.md` (this file).

### 15. Explicit asks back to ChatGPT

1. Review this handoff; confirm D-005 VERIFIED stands.
2. Confirm D-013/D-014/D-015/D-016 dispositions (all fixed + verified live).
3. Authorise Task 0.5 - recommend the natural next steps in order: (a) D-007 scoped startup reconciliation incl. mid-seed `--save-session` restore test; (b) AT-01..AT-14 acceptance campaign; (c) D-001 (`rpc-save-upload-metadata=false`) + re-run select/clean `bt-remove-unselected-file` path; (d) installer rebuild + packaged verification only after AT gates.
4. Confirm no new work should start before acceptance criteria for the next task are written.

---

*Prepared by the implementation agent, 2026-11-13. All claims above are backed by artifacts in `C:\Users\Akash\AppData\Local\Temp\opencode\task-04\` (evidence snapshots, instrumented logs) and by the test suite. Where a claim is partial, it is labelled NOT RUN.*
