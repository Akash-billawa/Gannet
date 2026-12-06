# HANDOFF - TASK 0.22: D-031 Lifecycle Closure and Adversarial Regression

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT
Corrects/updates the TASK 0.21 record. Everything below is observed evidence or explicitly flagged NOT EXECUTED.

Scope: D-031 only. No unrelated defects touched. No installer rebuilt. No git operations. R-01 untouched. Production %LOCALAPPDATA%\Gannet byte-identical (17/17). Canaries NONE. Working tree preserved.

---

## 1. Disposition: D-031 VERIFIED (with documented caveats)

Committed as a defect within D-031; reproduced and fixed. Reproduction: a legacy-state fixture (incomplete preallocated payload, persisted PayloadCompleteAtUtc, missing .aria2, cached descriptor) was adopted as Completed BEFORE this task. Harvest piece-evidence gate now correctly refuses it.

Fix: new `TorrentPayloadPieces.VerifySelected` (byte-level SHA-1 piece audit vs descriptor). Adopted only on `Verified`. Destructive-option exemption gated equivalently.

Honest legacy disposition: pre-existing persisted completion stamps are preserved; adoption now requires piece evidence. Resume-verified payloads adopt correctly; pieces mismatched -> Paused (safe).

## 2. Findings per phase

- Phase 1: size-only verification root cause; legacy false-stamp attack verified live; fixed in adoption seam (and destructive-option exemption). Metadata-unavailable case: refuses adoption honestly.
- Phase 2 (single-file): resume from interrupt; 16 MiB private fixture; SHA-256 match `689FA60D...`; pause/resume semantics correct; restart persists Completed without dialog replay.
- Phase 3 (multi-file): private fixture + public 4-file fixture; preallocated; interrupted; marker at top-directory (`.aria2`); resume completes; selected-payload hash match `7DDDC547...` / `E0749AC9...` respectively; restart persists Completed; no duplicate dialog.
- Phase 4 (ACL): deny-read ACL treated as Inaccessible (safe Paused, not adopted); restore + restart -> resume -> complete with piece verification.
- Phase 5 (notifications): integration evidence collected — gid mapping confirmed, outbox entries all delivered exactly once (6 actions, Status=2, Attempts=1), single dialog per completion, no duplicate dialogs across four distinct completed runs, payload-CompleteAtUtc stamped once per event.
- Phase 6 (regression): suite 849/849 (7 new facts), build 0/0, production 17/17, canaries NONE, D-026 untouched, D-001/D-029/D-030 untouched.

## 3. Countable artifacts

- `src/Gannet.Core/Engine/TorrentPayloadPieces.cs` (new)
- `src/Gannet.Shell/TorrentRecoveryService.cs` (adopt gate + destructive exemption gate)
- `src/Gannet.Core.Tests/TorrentPayloadPiecesTests.cs` (new, 7 facts)
- `docs/engineering/evidence/task-0.22-d031-lifecycle-2026-11-14/EVIDENCE.md` (this task's evidence)
- `docs/engineering/HANDOFF-task-0.22.md` (this file)

## 4. Final disposition

VERIFIED (with the caveats spelled out in the EVIDENCE file under "Remaining limitations"). Control returned to ChatGPT.
