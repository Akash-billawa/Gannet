# HANDOFF — TASK 0.27: D-023 Investigation + AT-04 Verification

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT.

Scope honored: D-023 reproduction attempt + AT-04 acceptance verification. **No source files were changed** (reproduction failed; per task instruction no fix was manufactured). No installer rebuild. No Git operations. No production-profile modification. D-001/D-024/D-025/D-026/D-029/D-030/D-031/D-032 untouched. Working tree unchanged at 102 entries.

## 1. D-023 disposition: **NOT REPRODUCED** (no fix manufactured)

The exact TASK 0.13 reproduction conditions were recreated live (disposable profile, private-fixture magnet with a wrong passkey against the loopback authenticated tracker; tracker logs `announce refused (missing or wrong passkey)`; the probe hangs for the full 300 s to the shell hard cancel).

Observed twice:
- 45 s hint appears exactly as specified (texts, Retry/Keep-waiting controls, "No file is being downloaded.").
- 300 s hard cancel fires with the terminal state ("Magnet metadata timed out / No response after 300 seconds from the swarm. / Metadata timed out after 5 minutes."), Retry visible, Keep waiting collapsed, Start disabled.
- **Retry restores the magnet fetching/waiting state within ~1 s** ("magnet · fetching file list · aria2c", "Magnet link · gannet-payload-small.bin · fetching file list…"), Start stays disabled.
- **The 45 s hint re-arms ~45 s after Retry**, the 300 s hard cancel re-fires identically, and a second Retry restores the waiting state again.

Screenshots: `evidence/task-0.27-2026-11-14/` (AT04-45s-hint, AT04-300s-terminal-timeout, AT04-retry-restores-waiting-state, AT04-retry-timers-rearmed, AT04-second-cycle-terminal, AT04-second-retry-restores).

Root-cause analysis of the 2026-11-13 observation:
- `OnRetryResolution` → `BeginProbe()` → `SetResolutionPending()` already re-enters the magnet-probe waiting state (outcome reset, hint re-armed) — the register's suggested "make OnRetryResolution re-enter the magnet-probe state" is already implemented behavior.
- The stale-tick guard already drops the previous probe's result: `ProbeMagnetMetadataAsync` returns early when `tick != _probeTick || !_isMagnet`.
- The probe runs on a dedicated ephemeral aria2c with zero session persistence, disposed on probe end (`SharedAria2Engine.GetProbeEngineAsync` / `ReleaseProbeEngineAsync` → `engine.DisposeAsync()`); the stale infohash registration behind aria2 `errorCode 12` cannot outlive the engine, and the retry spawns a fresh engine. D-030's architecture (delivered after 0.13's AT-04 pass) is the probable reason the symptom is gone.
- Note: the shell hard-cancel path cancels the linked token but never calls `TryForceRemoveAsync` — safe only while probe engines remain ephemeral. Documented as residual risk; pooling/reusing probe engines would regress this invariant.

No unverified fix was written. Extending scope (e.g., adding a force-remove call) was not done: it is not required by any reproduced failure, and manufacturing it without a live red is against the task restriction.

## 2. AT-04 exact criteria and results (from authoritative records)

| Criterion | Result | Evidence |
|---|---|---|
| 45 s hint texts + Retry/Keep waiting + "No file is being downloaded." | **PASS** (twice) | `AT04-45s-hint.png`, `AT04-retry-timers-rearmed.png` |
| Keep waiting suppresses the hint | unchanged from TASK 0.13 (PASS) — not re-exercised (no code change) | — |
| 300 s hard cancel (texts, Retry re-appears, probe force-removed) | **PASS** (twice) | `AT04-300s-terminal-timeout.png`, `AT04-second-cycle-terminal.png`; probe engine disposed |
| Retry restarts both timers | **PASS** (twice: hint re-armed ~45 s after each Retry; 300 s re-fired) | `AT04-retry-timers-rearmed.png` |
| Retry returns dialog to waiting state (D-023) | **PASS** — D-023 NOT REPRODUCED | `AT04-retry-restores-waiting-state.png`, `AT04-second-retry-restores.png` |
| peer/DHT counters in the UI | **NOT TESTED — feature missing from this build** (not a defect) | — |
| Fake clock | **NOT TESTED — none exists in the build** (real 300 s timers exercised) | — |

AT-04 disposition: probe-watchdog/retry legs **PASS (live)**. AT-04 remains PARTIAL overall only because peer/DHT counters and a fake clock are not implemented in the product. No criterion was substituted by a similar test; the prescribed live environment (loopback private tracker + synthetic passkey) was used.

## 3. Files changed

None (documents excepted):
- Docs: `DEFECT-REGISTER.md` (D-023 row → NOT REPRODUCED with evidence), `TEST-RESULTS.md` (AT-04 row + task block), this file, `evidence/task-0.27-2026-11-14/EVIDENCE.md`.

Source tree: **unchanged**. Working tree entries: **102** (same as pre-task).

## 4. Tests added

None (no code changes; nothing to regression-test beyond the existing suite).

## 5. Regression results

- Full automated suite: **863/863** passed (unchanged).
- D-032 focused artifact suite: green (unchanged).
- Release build: **0 errors, 0 warnings**.
- D-024/D-025/D-031/D-032 behavior: no code changes, so no regression surface; suite green.
- D-024 and D-032 tracker/passkey handling: not re-exercised with new traffic (no code changed); the TASK 0.26 live TEST A–I evidence still stands; all probes in this task reached the tracker with the magnet's own passkey semantics only.
- Production byte-identity: **17/17 identical** to the pinned baseline; sentinels **NONE** (recursive); test-fixture infohashes **NONE** in production.

## 6. D-032 compatibility

Unchanged (no code touched). The probe cache artifacts remain intact; D-032's protected-descriptor reuse path and tests are untouched and the suite is green.

## 7. Remaining defects and verification debt (kept visible)

D-031 acceptance debt (unchanged):
1. Real onDownloadComplete integration after seed-time expiry.
2. Genuine multi-file full-swarm verification.
3. Live outbox consumer integration.
4. Remaining unverified acceptance-test legs (AT-01, AT-06, AT-07, AT-10, AT-12, AT-13, AT-14 still PARTIAL; AT-11 BLOCKED).

Also open:
- D-023: NOT REPRODUCED — close-out decision (e.g., accept as fixed-by-architecture or leave OPEN with a note) belongs to ChatGPT.
- Missing features (not defects, but AT-04 cannot claim full PASS): peer/DHT counters in the magnet dialog; injectable fake clock for watchdog timing.
- Residual D-023-class risk if probe engines are ever pooled/reused (see §1).

## 8. Recommended next engineering task

Continue the locked AT campaign from the remaining PARTIAL tests — AT-01 (full end-to-end download path) is the highest-value next candidate, or ChatGPT may re-prioritize per the standing AT campaign order (e.g., AT-06/AT-07/AT-10). D-031 verification-debt legs (onDownloadComplete integration, multi-file full-swarm verification) should remain queued until they are feasible with the loopback fixture. Do not reopen D-023 without a fresh reproduction.

Control returned to ChatGPT.
