# EVIDENCE — TASK 0.27: D-023 + AT-04

Date: 2026-11-14
Scope: D-023 investigation/reproduction (P2), AT-04 acceptance verification.
Restrictions honored: NO code changes were made (reproduction failed; per task instruction, no fix was manufactured). No installer rebuild, no Git operations, no production-profile modification.
Disposable-profile fixture: private magnet `gannet-d030-verify-query.torrent` (infohash `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435`) with a WRONG passkey (`SYNTHETIC-WRONG-PASSKEY`) so the tracker (127.0.0.1:18904) refuses the announce (`announce refused (missing or wrong passkey)`, tracker log) and the probe hangs exactly like the dead-tracker magnet used in the original TASK 0.13 observation.

## D-023 — attempted reproduction, two full cycles

### Cycle 1
1. Magnet pasted at ~13:28:40. 45 s later the Running dialog showed the 45 s hint ("Still waiting for the swarm — more peers may be needed.", Retry + Keep waiting, "No file is being downloaded.") — `AT04-45s-hint.png`.
2. At ~13:33:45 the 300 s hard cancel fired:
   - Header: `magnet · timed out`
   - `Magnet metadata timed out` / `No response after 300 seconds from the swarm.`
   - `Metadata timed out after 5 minutes.` / `No file was downloaded. Retry when the swarm has more peers, or cancel.`
   - Retry button visible; Keep waiting hidden; Start disabled — `AT04-300s-terminal-timeout.png`.
3. **Retry clicked** → within ~1 s the dialog transitioned to `magnet · fetching file list · aria2c` / `Magnet link · gannet-payload-small.bin · fetching file list…`, Retry/Keep-waiting controls hidden (pending state) — `AT04-retry-restores-waiting-state.png`.
4. ~52 s after Retry, the 45 s hint re-armed (`Still waiting for the swarm — more peers may be needed.`, Retry + Keep waiting visible again) — `AT04-retry-timers-rearmed.png`. **"Retry restarts both timers" VERIFIED live.**

### Cycle 2 (repeat)
5. The retried probe hung again (wrong passkey); at ~13:40:44 the 300 s hard cancel fired again with the identical terminal state — `AT04-second-cycle-terminal.png`.
6. **Retry clicked again** → dialog returned to `magnet · fetching file list · aria2c` — `AT04-second-retry-restores.png`.

### D-023 disposition: NOT REPRODUCED (current build)

Observed:
- The dialog does NOT keep the terminal error state after Retry; Retry restores the waiting/fetching state and restarts both the 45 s and 300 s timers (twice verified).
- The probe engine lifecycle is per-probe and ephemeral (`SharedAria2Engine.GetProbeEngineAsync` / `ReleaseProbeEngineAsync`): each probe spawns a dedicated aria2c with zero session persistence, and the engine is disposed when the probe ends (`engine.DisposeAsync()`). The stale infohash registration that produced aria2 `errorCode 12` in TASK 0.13 cannot outlive the engine, and the retry spawns a brand-new engine.
- `ProbeMagnetMetadataAsync` OCE path: the shell's hard cancel cancels the linked token; the OCE propagates through `ScanWithEngineAsync`; the caller's `finally` releases the probe engine. The old bt-metadata-only job cannot collide with the retry.
- `OnRetryResolution` → `BeginProbe()` → `SetResolutionPending()` already re-enters the magnet-probe waiting state and re-shows Fetching; `CheckMagnetProbeTimeout` re-arms the 45 s/300 s timers via `StartMagnetProbeTimers(_probeTick)` and the stale-tick guard drops results from the previous probe (`if (tick != _probeTick || !_isMagnet) return;`).

Conclusion: the suggested remediation in the D-023 register entry ("make OnRetryResolution re-enter the magnet-probe state … stale-tick guard drop the previous job's terminal state") is already the implemented behavior in this build. The defect was observed 2026-11-13 (TASK 0.13, AT-04) — before the D-030 ephemeral dedicated probe-engine architecture and the D-024 clear-cycle work landed. **No fix was manufactured; the evidence documents the current behavior as correct.**

Residual D-023-class risk (documented, not actionable without a new reproduction):
- The shell's hard cancel path cancels the token but does not call `TryForceRemoveAsync` — the probe engine `finally` disposes the aria2 process instead, which is sufficient given the ephemeral design. If a future change reuses/pools probe engines, that assumption breaks; the register's suggested guard would then be required.

## AT-04 — acceptance criteria results (from authoritative records: HANDOFF-task-0.13, TEST-RESULTS, DEFECT-REGISTER)

| Criterion | Expected | Actual (this task, live) | Result |
|---|---|---|---|
| 45 s hint | At 45 s: "Still waiting for the swarm — more peers may be needed." + Retry/Keep waiting + "No file is being downloaded." | Exact texts observed (twice) — screenshots `AT04-45s-hint.png`, `AT04-retry-timers-rearmed.png` | **PASS** |
| Keep waiting | Suppresses the hint (tested in TASK 0.13) | Not re-exercised (no code change) | unchanged from 0.13 (PASS) |
| 300 s hard cancel | "Magnet metadata timed out" / "No response after 300 seconds" / "Metadata timed out after 5 minutes"; probe force-removed | Terminal state observed exactly (twice); probe job force-removed (ephemeral engine disposed) — `AT04-300s-terminal-timeout.png`, `AT04-second-cycle-terminal.png` | **PASS** |
| Retry restarts both timers | After Retry: waiting state restored; timers re-arm | Verified twice (screenshots above) | **PASS** |
| Retry restores waiting state | D-023 leg | Restores "fetching file list" pending state; Start stays disabled | **PASS** (D-023 NOT REPRODUCED) |
| peer/DHT counters | Show peer/DHT counts | **Not implemented in this build** (no UI/no counters anywhere) | NOT TESTED (missing feature, not a defect) |
| Fake clock | Test harness clock injection | None exists (300 s timers exercised live, not simulated) | NOT TESTED (none exists) |

AT-04 final disposition: **PARTIAL → PASS on the probe-watchdog/retry legs.** Peer/DHT counters and a fake clock are not implemented in this build and are recorded as missing features, not defects.

No AT-04 criterion was substituted by a similar test; results come from the prescribed live environment (loopback private fixture, synthetic passkey, disposable profile).

## Integrity

- Suite: **863/863** (unchanged — no code changes).
- Release build: **0 errors, 0 warnings**.
- Working tree: **102 changed/untracked entries** (unchanged from baseline — no files modified by this task).
- Production: **17/17 tracked files byte-identical** to the task023 pinned baseline.
- Canaries in production (`SYNTHETIC-PASSKEY`, `query-test`, `path-test`): **NONE** (recursive scan).
- Test-fixture infohashes in production: **NONE** (recursive scan).
- Test instances launched only with `--test-mode --test-profile <disposable>` (argvector verified); all closed cleanly; no production aria2 pids touched.
