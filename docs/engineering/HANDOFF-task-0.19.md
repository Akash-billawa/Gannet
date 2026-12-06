# HANDOFF - TASK 0.19: D-026 Correct Recovery of Preflight-Refused Torrent Rows

Date: 2026-11-14 - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Scope: **D-026 only.** D-001/D-029/D-030 not reopened. No installer rebuilt. No git operations/commits. R-01 not actioned. Production profile never migrated/rewritten (byte-identical 17/17). TASK 0.14/0.15/0.16/0.17/0.18 incident files untouched. Existing uncommitted work preserved.

---

## 1. D-026 disposition: VERIFIED — fixed and verified

Preflight-refused torrent rows no longer restore as Paused and no longer poison the startup-recovery gate. Genuine interrupted payloads are unchanged.

Exact root cause (established by inspection + live reproduction):
- A preflight refusal terminates the row as `State=Error` with the refusal diagnostic persisted before any engine job exists. The row still carries `TorrentInfoHash` (direct-file flow: assigned at preview; magnet flow: parsed from `xt`).
- At relaunch, `OnLoaded` restores the row faithfully (transient Paused in the object initializer, then `SetTerminated(Error, saved.Error)` reinstates the diagnostic).
- `RunTorrentRecoveryAsync` → `TorrentRecoveryService.ReconcileAsync` re-enters the row through the hash bucket: no engine job ever matched (never submitted with `rpc-save-upload-metadata=false` — payload jobs are never in `--save-session`), the payload never verifies (nothing ever downloaded — preallocation aside, the file does not even exist at the expected path), so the row was counted as **`missing engine job(s)`** and unconditionally `SetTerminated(Paused, "Torrent job not retained...")` — **replacing the refusal diagnostic**, and making `missing.Count >= 1`, i.e. `Recovery incomplete`. Rows that failed even earlier (no infohash) fed **`missingNoHash.Count >= 1`** with the same gate effect.
- `AddDownloadAsync` (every new torrent payload, 15 s + one re-reconciliation + 15 s) then silently refuses: `StatusLine.Text = "Torrent recovery is incomplete; Gannet will not start a new torrent job until recovery succeeds."` and **no row is created** — the failure mode is invisible in the downloads list.

## 2. Before/after state transitions

Before (reproduced pre-fix, profile `89ce22a2…`):
- CON: State=5 Error + diagnostic → (relaunch #1) in-memory Paused, gate closed → (relaunch #2, after a second add attempt persisted) downloads.json State=2, Error=None.
- illegal/traversal: State=5 Error + diagnostic → stayed Error (no hash) but counted in missingNoHash → gate closed ("0 reconciled, 2 missing engine job(s), 0 conflict(s), 2 row(s) with no infohash" for the CON row alone... (gate closed consistently across 3 restart cycles).

After (post-fix, profile `9017cc77…`):
- Same three refusals persist: **State=5 Error, diagnostics intact** across three restart cycles. The CON row never becomes Paused.
- Valid private payload completes with refused rows present; new payload completes **after** restart; completed rows remain Completed; mixed refused/completed/interrupted don't cross-contaminate.

## 3. Exact files changed

Source (the smallest safe correction — one method + one filter, no redesign):
- `src/Gannet.Shell/TorrentRecoveryService.cs` — new private predicate `IsNeverSubmittedTerminal(DownloadRow)`; `rowsWithHash` and `missingNoHash` now computed from `candidatesAll = rows.Where(!IsNeverSubmittedTerminal)`; gate formula untouched.

Documentation: `DEFECT-REGISTER.md` (D-026 → VERIFIED; new D-031 row), `TEST-RESULTS.md` (TASK 0.19), `TEST-ISOLATION.md`, `ROADMAP.md`, `RELEASE-CHECKLIST.md`, `REQUIREMENTS-TRACEABILITY.md`, `HANDOFF-task-0.19.md` (this file), `docs/engineering/evidence/task-0.19-d026-2026-11-14/EVIDENCE.md` (new).

**One code file changed. Nothing else.**

## 4. Reproduction evidence

Pre-fix profile `89ce22a2df7f2ea33c348af75769c77f`: three refusal fixtures ingested via the UI dialog (Add URL → dialog resolve → Start Download); full before/after inventories; relaunch #1/#2/#3 gate behaviour; exact persisted states recorded (committed in evidence).
Post-fix profile `9017cc77fe330719e3b5e5371ffdc06f`: identical sequence with the fix → all classification correct.

## 5. Refused-row restart behaviour (post-fix)

State=5 Error + the exact refusal diagnostic persist across 3 restart cycles. Never Paused. Never gate the recovery pass.

## 6. Genuine interrupted-download recovery behaviour (post-fix)

Partial single-file private payload (`gannet-d026-big2`, 16 MiB, aria2 **preallocated** full declared size, interrupted at ~5–50%, `.aria2` present): at relaunch the row re-entered recovery as **gid d7fd7bc… persisted** → `IsRecoverableRow` → entered `rowsWithHash` unchanged by the fix. **But see §9-① / D-031:** the size-based `VerifyPayloadSelection` reported the preallocated partial file as complete; recovery re-marked the row Completed and stamped `PayloadCompleteAtUtc`, although the bytes are preallocation garbage (payload SHA-256 `D5C4F4A6…` ≠ fixture `689fa60d…`). The row never poisoned anything afterward (it became Completed); the behaviour at that seam is a separate defect.

## 7. New payload submission after restart (post-fix)

Private fixture payload completes after two restarts with the refusal rows present (d008-big magnet, 8 MiB, hash matches fixture). Gate opens once refuse-through-verify reconcile is satisfied.

## 8. Mixed-row and repeated-restart results

Three restart cycles; refused (Error) × completed (query, d008 big) × interrupted (big2): no cross-contamination after the fix. Refused rows never re-appear as recovery candidates. Suite 836/836.

## 9. Test-suite, build, remaining limitations

Suite **836/836**; Release build **0/0**. Production `%LOCALAPPDATA%\Gannet` 17/17 byte-identical. Test-mode launches with argument vector asserted before each launch; disposable profiles only.

① **D-031 (OPEN, P1) — discovered during the interrupted leg, NOT fixed (out of scope).** `VerifyPayloadSelection` is size-based; an aria2 preallocated partial payload falsely verifies complete at relaunch (→ re-marked Completed, stamped, completion dialog replays, corrupt bytes served as complete). Multi-file is the same class. Fix candidates: honor the `.aria2` piece bitmap / require `check-integrity=true` re-add before adopting preallocated single-file payloads; piece-level verification for multi-file.

② AT-02 not re-run. AT-04/AT-06 implications now unblocked (gate no longer poisoned by refused rows).
③ Refused-row UI removal flow not exercised (empty UIA tree on the main grid after restarts; no DeskPet path used).
④ In-memory Paused flip (pre-fix) was code-certain but not UI-observed; persisted evidence complete after second restart.
⑤ `KeepFetchedMetadata=true` residual unchanged (documented in TASK 0.18; relevant only to a future magnet-fetch-in-payload flow).

## 10. Production isolation evidence

Canaries clean (`query-test`, `path-test`, `SYNTHETIC-PASSKEY`) in both profiles; production profile untouched; no registry/manifest/autostart/installed-binary changes; nobody killed production orphan aria2 (pids 21064/28728/23384 untouched). Loopback fixtures only.

## 11. Recommended next task

**D-031 (P1, OPEN)** — piece-level payload verification at startup reconcile (single-file via `.aria2` bitmap / check-integrity re-add; multi-file per-file piece hashes). This is an integrity defect that can mark corrupt data Completed; it should be closed before AT campaign work re-runs resume legs. D-024 and D-025 remain natural follow-ons, then the AT campaign. Per ChatGPT's stated order, D-024 and D-025 were the next priorities — this report recommends D-031 first, but the decision is yours.

**Next review checkpoint for ChatGPT:** whether the recovery gate is *genuinely* fixed (not bypassed) — the classification was corrected at the source (`IsNeverSubmittedTerminal`), the gate formula and non-submitted-only semantics are unchanged; genuine interrupted payloads are untouched by the filter.
