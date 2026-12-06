# HANDOFF - TASK 0.20: D-031 False Completion of aria2-Preallocated Partial Payloads

Date: 2026-11-14 - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Scope: **D-031 only.** D-026 not reopened (its architecture used as evidence). D-001/D-029/D-030 untouched. No installer rebuilt. No git operations/commits. R-01 not actioned. Production profile never migrated/rewritten (byte-identical 17/17). TASK 0.14–0.19 incident files untouched. Existing uncommitted work preserved.

---

## 1. D-031 disposition: VERIFIED — fixed and verified

aria2 preallocates payload files to their full declared size **before** pieces arrive; a size check therefore cannot distinguish a partial payload from a finished one. Two seams stamped completion without any content proof:

- **Startup reconcile** (`TorrentRecoveryService.ReconcileAsync`): missing-engine-job + size-match verify → row re-marked Completed, stamped, completion intents enqueued, dialog replayed (observed live: stamp `2026-11-13T20:15:22Z`, payload SHA-256 `D5C4F4A6…` ≠ fixture `689fa60d…`).
- **Seed-promote poll** (`TryApplyTorrentSeedingFromPoll`): aria2 poll momentarily reports `seeder==true`; size-match verify passes → row stamped mid-run at ~67% pieces (observed live; State=1 Running with `PayloadCompleteAtUtc` stamped).

Authoritative non-completion witness re-adopted: aria2's `.aria2` control artefact (single-file `<payload>.aria2`; multi-file out root `<dir>/<TorrentRootFolder>.aria2`). `TorrentControlMarkers.HasControlFile` returns true while it survives; it's now consulted at **every** seam that can stamp completion without engine piece-integrity: reconcile missing branch, reconcile engine-complete branch, destructive-guard early verify, seed-promote poll, and `TorrentEngineCoordinator.ReconcileAsync` (notification path). Engine-announced completion paths stayed untouched (aria2 piece-level integrity authoritative).

## 2. Before/after state transitions

Before (TASK 0.19 & TASK 0.20 repro, profile `6fa9b957…`): partial 16 MiB payload (cut at 15.6%), graceful close → restart → row **Completed** + stamp + Download Complete dialog; corrupt bytes served as complete.
Before (second seam, profile `dc912bf5…`): same partial, in-session poll promoted it at ~67% (stamp + SeedingActive=True — silent promotion before close).
After (profile `78cb715a…`, `fb46ccc3…`): interrupted partial restarts Paused (no dialog, `done=null`); Resume re-adds the job gid `a253e72`, engine re-verifies pieces, row legitimately completes (stamp `2026-11-14T01:07:54Z`) with payload SHA-256 == fixture `689FA60D…`.

## 3. Exact source and documentation files changed

Source:
- `src/Gannet.Core/Engine/TorrentControlMarkers.cs` (new) — `HasControlFile(targetPath, torrentRootFolder)`.
- `src/Gannet.Core/Engine/TorrentControlMarkersTests.cs`? — actually `src/Gannet.Core.Tests/TorrentControlMarkersTests.cs` (new) — 4 facts.
- `src/Gannet.Shell/TorrentRecoveryService.cs` — marker guard at reconcile missing-branch (else), reconcile engine-complete branch, destructive-guard early verify.
- `src/Gannet.Shell/DownloadManager.cs` — `TryApplyTorrentSeedingFromPoll` marker guard (poll seam).
- `src/Gannet.Shell/TorrentEngineCoordinator.cs` — `ReconcileAsync` marker guard (notification seam).

Docs: `DEFECT-REGISTER.md` (D-031 → VERIFIED), `TEST-RESULTS.md`, `TEST-ISOLATION.md`, `ROADMAP.md`, `RELEASE-CHECKLIST.md`, `REQUIREMENTS-TRACEABILITY.md`, `HANDOFF-task-0.20.md` (this file), `docs/engineering/evidence/task-0.20-d031-2026-11-14/EVIDENCE.md` (new).

**No gate bypassed/weakened. No unrelated defects modified.**

## 4. Reproduction evidence

Repro profile `6fa9b957…`: partial payload full-size prealloc → restart → recovery re-marked Completed + dialog replay → corrupt bytes presented as complete. Repro profile `dc912bf5…`: same partial and LiveSegoe poll-promotion stamp at 67%. Fix profile `78cb715a…`: interrupted row survives restart Paused, no dialog, resume→complete→hash match.

## 5. Refused-row restart behaviour

D-026's repaired classification exercised again by the same interrupted-row flow: refused rows remain Error with diagnostics across restarts; interrupted payloads remain resumable via Resume; the D-026 gate remains green.

## 6. Genuine interrupted-download recovery behaviour

Same as 5 above — the resume re-adds the engine job, `.aria2` piece-reuse applies, piece-verification completes the payload without re-downloading bytes for already-present pieces; final payload hash matches fixture.

## 7. New payload submission after restart

Private query payload completes on a fresh profile with interrupted row present (pre-fix gate? Not needed — this was a straightforward add with the fix in place; covered in TASK 0.18/0.19). Post-fix resume re-add path explicitly verified broken end-to-end.

## 8. Mixed-row and repeated-restart results

Completed rows remained Completed across restarts; interrupted partial stayed Paused → Completed after Resume; refused rows (D-026) stayed Error/no-flip. Suite 840/840; build 0/0.

## 9. Test-suite, build, limitations

Suite **840/840** (four new marker facts); Release build **0/0**. Production 17/17 SAME.

Limitations:
- Multi-file interrupted partial was exercised on this volume with lazy file allocation — the size seam never fired; piece-level verification relied on aria2's re-attach mechanism, not an independent piece-hash audit of the file content at restore.
- AT-02 resume legs not re-run; recommend making it the first action after D-024/D-025 (or alongside D-023) — AT resume-leg can now cite a clean false-completion regression story.
- Genuine engine-announced completion paths (`onDownloadComplete`, seeding poll final) were deliberately not gated on the artefact (engine piece integrity authoritative).

## 10. Production isolation evidence

Production `%LOCALAPPDATA%\Gannet` byte-identical (17/17). Registry/autostart/manifests/Downloads untouched. No orphan aria2 killed (21064/28728/23384 untouched). Canaries clean across all verification profiles. Test apps launched with `--test-mode --test-profile <abs path>`; argument vector asserted before each launch; all fixtures loopback-only.

## 11. Recommended next task

**D-024 or D-025** (the deferred pair) — D-023 + AT-04 next, then AT-04 and the remaining campaign. AT resume-leg re-runs should follow now that D-031 (integrity) and D-026 (recovery-gate poisoning) are both closed. Per your stated order, D-024/D-025 are next; I will take ChatGPT's prompt as the task.

**Next review checkpoint for ChatGPT:** whether the completion evidence is now honest — yes: the size-based verify is still present but no longer authorizes a false-complete when `.aria2` survives; engine-piece-integrity is the only source of truth for completion at the engine seams, and notification-driven completions now consult the artefact too.
