# TASK 0.80 DeskPet DP matrix — current evidence status

| DP | Status | Evidence |
|---|---|---|
| 01 panel renders + local ratio | PASS (live UI) | `DP-80-01/observed.md` + screenshots |
| 02 explicit add options (T8) + event distinction | PASS (real engine + pins) | `DP-80-02/observed.md`, `build/P-80-02-lifecycle.json`, `integration/dp80live.json` getOption readback 2.0/0 |
| 03 ratio ledger correctness | PASS (real engine) | `DP-80-03/observed.md`, `integration/dp80live.json` — tellStatus seeder=true, formula matches |
| 04 ratio/time goal met | PASS (real engine) | `DP-80-04/observed.md` — force-save before stop, .aria2 + payload preserved |
| 05 time goal met | PINNED | `Evaluator_TimeGoalMetWhenElapsedReached`; live leg same as DP-80-04 |
| 06 pause/resume seed + queue restore | PASS (real engine) | `DP-80-06/observed.md` — Gate pause/resume, position_restored=true, queue order unchanged |
| 07 force-stop private AskFirst | PINNED | `Controller_PrivateTrackerForceStopAskFirst`, `ForceStopPreservesPayload` |
| 08 bt-seed-unverified warning | PINNED | `UnverifiedWarningWhenBtSeedUnverifiedTrue` |
| 09 queue lane regression | PINNED | `LaneAssigner_SeedingLaneUsedByF5`, `F21_NoChangePositionOutsideSeedResume` |
| 10 Doctor sees seeding state | PINNED | `Doctor_SeedingGoalMetFeedsCompleteTransition`, `Doctor_SeedingStalledSurfacedSuggest` |
| 11 profile switch preserves Locked goal | PINNED | `Profile_LockedGoalPreserved`, `SeedGoalStore_LockedGoalNeverChangedByProfile` |
| 12 unlimited warning | PINNED | `UnlimitedWarning_FiresOnce` |
| 13 100-seed-goal soak | PASS | `soak/DP-80-13.json` (100 goals, 20 cycles, no unlimited completions) |
| 14 redaction byte scan | PASS | `DP-80-14/observed.md` — zero hits (`integration/DP-80-14-scan.json`) |
| 15 pre-run design review | PASS | `deepseek/review-DP-80-15.md` — expected_failure_class=evaluator |
| 16 post-run log gap / classification | PASS | `deepseek/review-DP-80-16.md` — expected_failure_class=controller |
| 17 tracker vs local ratio review | PASS | `deepseek/review-DP-80-17.md` — 3 divergences; F16 note confirmed |
| 18 time goal semantics review | PASS | `deepseek/review-DP-80-18.md` — found + fixed persisted payload-complete timer |

Build 0/0; 1780 Core + 4 Installer; 45 §5 pins. Live DP legs not yet run are recorded here as
PINNED/PENDING, not as PASS — per the spec's "missing observed.md = test did not run" rule.
