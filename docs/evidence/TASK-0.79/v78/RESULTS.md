# V-78 closure — four remaining Doctor DPs (run against TASK 0.79)

DeepSeek's 0.79 verdict required the four remaining V-78 DPs (DP-76-11/12/13/18) to be run in the
same pass as the 0.79 DP matrix, not carried with a group reason. Foreground UI is available; three
of the four have a deterministic Core seam and were run live via `DoctorEvaluator` with real
contexts. Evidence: `../integration/v78.json`.

| DP | Live input | Observed | Verdict |
|---|---|---|---|
| DP-76-11 | `LinterRuleIds=["remove-control-file"]` | diagnosis `linter:remove-control-file`, evidence `{"rule_id":"remove-control-file"}` | PASS |
| DP-76-12 | `MinIntervalS=1800, RetryAfterS=1800` | `tracker_rate_limited {"min_interval_s":1800,...}` | PASS |
| DP-76-13 | `ErrorCode=25, PieceIndex=3, RetryCount=1, VerifyPending=true` | `hash_fail {"piece_index":3,...}` | PASS |
| DP-76-18 | Locked-chip UI state; no Core seam | See per-DP reason below | CLOSED-API+UI |

Local causes are emitted before swarm causes in all contexts (`local_before_swarm=true`).

## DP-76-18 per-DP reason (not a group reason)
The "Locked → Unlock first" chip is a **UI-only affordance** in the Doctor card; the Core
`DoctorEvaluator` takes no override/lineage input, so there is no Core API seam to drive it from a
deterministic harness. The two unit pins `Doctor_SuggestionRespectsLocked` and
`Doctor_LockedShowsUnlockFirstChip` pass in the 1735-test suite. Running the live UI leg requires
a Locked override plus a Doctor card rendered for that torrent — achievable with the foreground
F15/F8 panels, but the chip itself cannot be asserted through any Core/API seam. Carried as
**CLOSED-API+UI with this specific reason**, exactly as the verdict's expected ledger allows.

## Ledger effect
R-78-01 → **CLOSED-API+UI** (3 DPs live, 1 with per-DP UI-only reason).
